using EtkiAlani.Modeller.Kullanici;

namespace Masaustu.Yardimcilar;

/// <summary>
/// Her sayfanın açılması için gereken yetki. Menü, ana sayfa kısayolları, genel arama ve sayfalar arası geçişler
/// aynı kapıdan (NavigasyonServisi) geçer; böylece menüde gizlenen sayfa başka bir düğmeyle de açılamaz.
/// Listede olmayan sayfa (ana sayfa, ticari işlemler merkezi) herkese açıktır; veriyi yine servisler denetler.
/// </summary>
public static class SayfaYetkileri
{
    private static bool Muhasebe(KullaniciYetkileri y) => y.MuhasebeFisGoruntule || y.HesapPlaniYonet || y.MizanGoruntule;

    private static readonly Dictionary<string, (Func<KullaniciYetkileri, bool> Izin, string Ad)> Tablo = new()
    {
        ["Musteri"] = (y => y.CariGoruntule, "Cari Görüntüleme"),
        ["CariEkle"] = (y => y.CariEkle || y.CariDuzenle, "Cari Ekleme"),
        ["CariSil"] = (y => y.CariSil, "Cari Silme"),
        ["Urun"] = (y => y.StokGoruntule, "Stok Görüntüleme"),
        ["UrunEkle"] = (y => y.StokEkle || y.StokDuzenle, "Stok Ekleme"),
        ["UrunSil"] = (y => y.StokSil, "Stok Silme"),
        ["Depo"] = (y => y.DepoGoruntule, "Depo Görüntüleme"),
        ["Satis"] = (y => y.SatisYap, "Hızlı Satış"),
        ["Irsaliye"] = (y => y.IrsaliyeGoruntule, "İrsaliye Görüntüleme"),
        ["Siparis"] = (y => y.IrsaliyeGoruntule || y.FaturaGoruntule, "Sipariş Görüntüleme"),
        ["FaturaEkle"] = (y => y.FaturaOlustur, "Fatura Oluşturma"),
        ["Fatura"] = (y => y.FaturaGoruntule, "Fatura Görüntüleme"),
        ["Kasa"] = (y => y.KasaYonet, "Kasa Yönetimi"),
        ["Banka"] = (y => y.BankaGoruntule, "Banka Görüntüleme"),
        ["Tahsilat"] = (y => y.TahsilatYap, "Tahsilat"),
        ["Odeme"] = (y => y.OdemeYap, "Ödeme"),
        ["CekSenet"] = (y => y.CekSenetGoruntule, "Çek/Senet Görüntüleme"),
        ["Finans"] = (y => y.FinansGoruntule, "Finans Görüntüleme"),
        ["HesapPlani"] = (Muhasebe, "Muhasebe"),
        ["YevmiyeFis"] = (y => y.MuhasebeFisGoruntule, "Muhasebe Fişi Görüntüleme"),
        ["YevmiyeDefteri"] = (y => y.MuhasebeFisGoruntule || y.MizanGoruntule, "Yevmiye Defteri Görüntüleme"),
        ["BuyukDefter"] = (y => y.MuhasebeFisGoruntule || y.MizanGoruntule, "Büyük Defter"),
        ["Muavin"] = (y => y.MuhasebeFisGoruntule || y.MizanGoruntule, "Muavin Defter"),
        ["Mizan"] = (y => y.MizanGoruntule, "Mizan Görüntüleme"),
        ["MuhasebeBaglanti"] = (y => y.HesapPlaniYonet, "Hesap Planı Yönetimi"),
        ["MuhasebeSaglik"] = (y => y.MuhasebeFisGoruntule, "Muhasebe Fişi Görüntüleme"),
        ["DovizKur"] = (y => Muhasebe(y) || y.FinansGoruntule, "Döviz Kurları"),
        ["YilSonu"] = (Muhasebe, "Muhasebe"),
        ["KdvMahsup"] = (Muhasebe, "Muhasebe"),
        ["MaliTablolar"] = (Muhasebe, "Muhasebe"),
        ["Demirbas"] = (Muhasebe, "Muhasebe"),
        ["GiderPusulasi"] = (y => Muhasebe(y) || y.FaturaGoruntule, "Gider Pusulası"),
        ["Personel"] = (y => y.PersonelGoruntule, "Personel Görüntüleme"),
        ["Rapor"] = (y => y.RaporGoruntule, "Rapor Görüntüleme"),
        ["Ayarlar"] = (y => y.AyarlariYonet || y.KullaniciYonet, "Ayarlar"),
        ["Kullanicilar"] = (y => y.KullaniciYonet, "Kullanıcı Yönetimi"),
        ["FirmaIslemleri"] = (y => y.AyarlariYonet, "Firma / Şube Yönetimi"),
    };

    /// <summary>Sayfa açılabiliyorsa null; açılamıyorsa kullanıcıya gösterilecek gerekçe.</summary>
    public static string? Engel(string sayfa, Func<Func<KullaniciYetkileri, bool>, bool> yetkiliMi)
    {
        if (!Tablo.TryGetValue(sayfa, out var kural) || yetkiliMi(kural.Izin)) return null;
        return $"Bu sayfayı açma yetkiniz yok ('{kural.Ad}' yetkisi gerekir). Yöneticinizden yetki isteyebilirsiniz.";
    }

    public static bool Acabilir(string sayfa, Func<Func<KullaniciYetkileri, bool>, bool> yetkiliMi) => Engel(sayfa, yetkiliMi) == null;
}
