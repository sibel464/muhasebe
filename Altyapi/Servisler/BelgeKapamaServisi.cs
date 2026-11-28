using Altyapi.Veri;
using EtkiAlani.Modeller.Finans;
using EtkiAlani.Modeller.Cari;
using Microsoft.EntityFrameworkCore;
using Uygulama.Arayuzler;

namespace Altyapi.Servisler;

public sealed class BelgeKapamaServisi : IBelgeKapamaServisi
{
    private readonly MuhasebeBaglami _baglam;
    private readonly IKullaniciServisi? _kullaniciServisi;

    public BelgeKapamaServisi(MuhasebeBaglami baglam, IKullaniciServisi? kullaniciServisi = null)
    {
        _baglam = baglam;
        _kullaniciServisi = kullaniciServisi;
    }

    // Oturum yoksa (servis elle kurulmuşsa) işlem yapılmaz: yetki denetimi atlanamaz.
    private IKullaniciServisi Oturum => _kullaniciServisi ?? throw new YetkisizErisimException("Oturum doğrulama");

    public async Task<IReadOnlyList<AcikBelge>> AcikBelgeleriGetirAsync(int cariKartId)
    {
        Oturum.YetkiKontrolEt(y => y.CariGoruntule || y.TahsilatYap || y.OdemeYap, "Açık belgeleri görüntüleme");
        var hareketler = await _baglam.CariHareketler.AsNoTracking()
            .Where(c => c.CariKartId == cariKartId && !c.Silindi)
            .OrderBy(c => c.Tarih).ThenBy(c => c.Id)
            .ToListAsync();

        // İptal edilen fatura ile "-IPTAL" ters kaydı birbirini götürür; ikisi de kapatılacak belge değildir.
        var iptalNolari = hareketler.Where(c => c.BelgeNo?.EndsWith("-IPTAL", StringComparison.Ordinal) == true)
            .Select(c => c.BelgeNo![..^"-IPTAL".Length]).ToHashSet();
        bool Haric(CariHareket c) => c.BelgeNo != null && (iptalNolari.Contains(c.BelgeNo) || c.BelgeNo.EndsWith("-IPTAL", StringComparison.Ordinal));

        var dahil = hareketler.Where(c => !Haric(c)).ToList();
        var haricIdler = hareketler.Where(Haric).Select(c => c.Id).ToHashSet();
        var acik = dahil.ToDictionary(c => c.Id, c => (c.Borc > 0 ? c.Borc : c.Alacak) - c.KapaliTutar);

        // İptal edilmiş belgeye yapılmış kapama, ödemeyi bağlamaz: tahsil edilen para carinin alacağı olarak açık kalır.
        if (haricIdler.Count > 0)
        {
            var idler = hareketler.Select(c => c.Id).ToList();
            var kapamalar = await _baglam.BelgeKapamalar.AsNoTracking()
                .Where(k => !k.Silindi && (idler.Contains(k.FaturaCariHareketId) || idler.Contains(k.OdenenCariHareketId)))
                .Select(k => new { k.FaturaCariHareketId, k.OdenenCariHareketId, k.KapananTutar }).ToListAsync();
            foreach (var k in kapamalar)
            {
                if (haricIdler.Contains(k.FaturaCariHareketId) && acik.ContainsKey(k.OdenenCariHareketId)) acik[k.OdenenCariHareketId] += k.KapananTutar;
                else if (haricIdler.Contains(k.OdenenCariHareketId) && acik.ContainsKey(k.FaturaCariHareketId)) acik[k.FaturaCariHareketId] += k.KapananTutar;
            }
        }

        // Belgeyle eşleştirilmeden kaydedilmiş karşı kayıtlar (peşin faturanın kendi tahsilatı, belge seçilmeden alınan
        // tahsilat/çek) açık belge listesinde de düşülür; yoksa ödenmiş fatura "açık" görünür, listenin toplamı cari bakiyesini
        // tutmaz ve kullanıcı ödenmiş faturayı yeniden kapatmaya çalışır. Önce aynı belgenin kendi ödemesi, sonra en eski
        // borç en eski alacakla (yaşlandırma raporuyla aynı sıra) mahsup edilir.
        var borclar = dahil.Where(c => c.Borc > 0).ToList();
        var alacaklar = dahil.Where(c => c.Borc <= 0).ToList();
        void Mahsup(CariHareket x, CariHareket y)
        {
            var tutar = Math.Min(acik[x.Id], acik[y.Id]);
            if (tutar <= 0) return;
            acik[x.Id] -= tutar; acik[y.Id] -= tutar;
        }
        foreach (var o in alacaklar.Concat(borclar).Where(c => c.BelgeNo != null && (c.HareketTuru is CariHareketTuru.Tahsilat or CariHareketTuru.Odeme)))
            foreach (var belge in (o.Borc > 0 ? alacaklar : borclar).Where(c => c.BelgeNo == o.BelgeNo && c.IlgiliBelgeId == o.IlgiliBelgeId && c.Id != o.Id))
                Mahsup(o, belge);
        int i = 0, j = 0;
        while (i < borclar.Count && j < alacaklar.Count)
        {
            if (acik[borclar[i].Id] <= 0) { i++; continue; }
            if (acik[alacaklar[j].Id] <= 0) { j++; continue; }
            Mahsup(borclar[i], alacaklar[j]);
        }

        var acikBelgeler = new List<AcikBelge>();
        foreach (var c in dahil)
        {
            var toplamTutar = c.Borc > 0 ? c.Borc : c.Alacak;
            var acikTutar = acik[c.Id];
            if (acikTutar <= 0) continue;
            var hamAcik = toplamTutar - c.KapaliTutar;
            var dovizAcik = (c.DovizBorc > 0 ? c.DovizBorc : c.DovizAlacak) - c.KapaliDovizTutar;
            if (hamAcik > 0 && acikTutar < hamAcik) dovizAcik = Math.Round(dovizAcik * acikTutar / hamAcik, 2);
            acikBelgeler.Add(new AcikBelge(c.Id, c.Tarih, c.Aciklama, c.BelgeNo, toplamTutar, acikTutar, dovizAcik, c.Borc > 0));
        }

        return acikBelgeler.OrderBy(x => x.Tarih).ToList();
    }

    public async Task<BelgeKapama> KapatAsync(int odenenCariHareketId, int faturaCariHareketId, decimal tutar, decimal dovizTutar = 0)
    {
        Oturum.YetkiKontrolEt(y => y.TahsilatYap || y.OdemeYap, "Belge kapama");
        if (tutar <= 0) throw new ArgumentException("Kapama tutarı 0'dan büyük olmalıdır.");

        await using var tx = await _baglam.Database.BeginTransactionAsync();
        try
        {
            var odenen = await _baglam.CariHareketler.SingleOrDefaultAsync(x => x.Id == odenenCariHareketId)
                ?? throw new KeyNotFoundException("Ödenen cari hareket bulunamadı.");

            var fatura = await _baglam.CariHareketler.SingleOrDefaultAsync(x => x.Id == faturaCariHareketId)
                ?? throw new KeyNotFoundException("Kapatılacak belge bulunamadı.");

            var odenenToplam = odenen.Borc > 0 ? odenen.Borc : odenen.Alacak;
            var odenenAcik = odenenToplam - odenen.KapaliTutar;

            var faturaToplam = fatura.Borc > 0 ? fatura.Borc : fatura.Alacak;
            var faturaAcik = faturaToplam - fatura.KapaliTutar;

            if (tutar > odenenAcik) throw new InvalidOperationException($"Kapama tutarı ödeme bakiyesinden büyük olamaz. Kalan: {odenenAcik}");
            if (tutar > faturaAcik) throw new InvalidOperationException($"Kapama tutarı belge bakiyesinden büyük olamaz. Kalan: {faturaAcik}");

            var kapama = new BelgeKapama
            {
                OdenenCariHareketId = odenenCariHareketId,
                FaturaCariHareketId = faturaCariHareketId,
                KapananTutar = tutar,
                KapananDovizTutar = dovizTutar,
                KapamaTarihi = DateTime.UtcNow
            };

            odenen.KapaliTutar += tutar;
            odenen.KapaliDovizTutar += dovizTutar;
            odenen.GuncellemeTarihi = DateTime.UtcNow;

            fatura.KapaliTutar += tutar;
            fatura.KapaliDovizTutar += dovizTutar;
            fatura.GuncellemeTarihi = DateTime.UtcNow;

            _baglam.BelgeKapamalar.Add(kapama);
            await _baglam.SaveChangesAsync();
            await tx.CommitAsync();

            return kapama;
        }
        catch
        {
            await tx.RollbackAsync();
            throw;
        }
    }

    public async Task IptalEtAsync(int kapamaId)
    {
        Oturum.YetkiKontrolEt(y => y.FinansIptal || y.TahsilatYap || y.OdemeYap, "Belge kapama iptali");
        await using var tx = await _baglam.Database.BeginTransactionAsync();
        try
        {
            var kapama = await _baglam.BelgeKapamalar.SingleOrDefaultAsync(x => x.Id == kapamaId)
                ?? throw new KeyNotFoundException("Kapama kaydı bulunamadı.");

            if (kapama.Silindi) throw new InvalidOperationException("Bu kayıt zaten iptal edilmiş.");

            var odenen = await _baglam.CariHareketler.SingleOrDefaultAsync(x => x.Id == kapama.OdenenCariHareketId);
            var fatura = await _baglam.CariHareketler.SingleOrDefaultAsync(x => x.Id == kapama.FaturaCariHareketId);

            if (odenen != null)
            {
                odenen.KapaliTutar -= kapama.KapananTutar;
                odenen.KapaliDovizTutar -= kapama.KapananDovizTutar;
                odenen.GuncellemeTarihi = DateTime.UtcNow;
            }

            if (fatura != null)
            {
                fatura.KapaliTutar -= kapama.KapananTutar;
                fatura.KapaliDovizTutar -= kapama.KapananDovizTutar;
                fatura.GuncellemeTarihi = DateTime.UtcNow;
            }

            kapama.Silindi = true;
            kapama.SilinmeTarihi = DateTime.UtcNow;
            
            await _baglam.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch
        {
            await tx.RollbackAsync();
            throw;
        }
    }
}
