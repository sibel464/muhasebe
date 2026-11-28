using System.Windows;
using System.Windows.Controls;
using EtkiAlani.Modeller.Cari;
using EtkiAlani.Modeller.Finans;
using Masaustu.GorunumModelleri;
using Uygulama.Arayuzler;

namespace Masaustu.Gorunumler.Pencere;

public partial class CekSenetDurumPenceresi : Window
{
    private readonly ICekSenetServisi _cekSenetServisi;
    private readonly IKasaServisi _kasaServisi;
    private readonly IBankaServisi _bankaServisi;
    private readonly ICariServisi _cariServisi;
    private readonly CekSenetOzet _kayit;
    private CariKart? _ciroCari;

    private List<HesapSecimOge> _hesaplar = new();

    public CekSenetDurumPenceresi(
        ICekSenetServisi cekSenetServisi, 
        IKasaServisi kasaServisi, 
        IBankaServisi bankaServisi, 
        ICariServisi cariServisi,
        CekSenetOzet kayit)
    {
        InitializeComponent();
        _cekSenetServisi = cekSenetServisi;
        _kasaServisi = kasaServisi;
        _bankaServisi = bankaServisi;
        _cariServisi = cariServisi;
        _kayit = kayit;

        BelgeOzetTxt.Text = $"{kayit.Tur} (No: {kayit.BelgeNo})";
        CariOzetTxt.Text = $"Cari: {kayit.CariUnvan} | Keşideci: {kayit.Kesideci}";
        TutarOzetTxt.Text = $"{kayit.Tutar:N2} ₺";

        var secenekler = Altyapi.Servisler.CekSenetServisi.IzinliDurumlar(kayit.TurKodu, kayit.DurumKodu)
            .Select(d => new DurumSecenegi(d, SecenekAdi(d, kayit.TurKodu, kayit.DurumKodu))).ToList();
        DurumCombo.ItemsSource = secenekler;
        if (secenekler.Count == 0)
        {
            IslemYokTxt.Text = $"'{kayit.Durum}' durumundaki belge için yapılacak işlem kalmadı.";
            IslemYokTxt.Visibility = Visibility.Visible;
            KaydetButonu.IsEnabled = false;
        }
        else
        {
            // En olağan işlem seçili gelir: alınan çekte tahsil, verilen çekte ödeme.
            DurumCombo.SelectedItem = secenekler.FirstOrDefault(s => s.Durum is CekSenetDurumu.TahsilEdildi or CekSenetDurumu.Odendi) ?? secenekler[0];
        }
        HesaplariYukle();
    }

    private static string SecenekAdi(CekSenetDurumu d, CekSenetTuru tur, CekSenetDurumu mevcut)
    {
        var alinan = tur is CekSenetTuru.AlinanCek or CekSenetTuru.AlinanSenet;
        return d switch
        {
            CekSenetDurumu.TahsilEdildi => mevcut == CekSenetDurumu.TahsileVerildi ? "Tahsil Edildi (bankadan para girişi)" : "Tahsil Edildi (kasaya / bankaya para girişi)",
            CekSenetDurumu.CiroEdildi => "Ciro Edildi (tedarikçiye borç kapatma)",
            CekSenetDurumu.TahsileVerildi => "Tahsile Verildi (bankaya takasa)",
            CekSenetDurumu.TeminataVerildi => "Teminata Verildi",
            CekSenetDurumu.Portfoyde => mevcut == CekSenetDurumu.TahsileVerildi ? "Portföye Geri Al (bankadan geri alındı)" : "Portföye Geri Al",
            CekSenetDurumu.Odendi => "Ödendi (kasadan / bankadan para çıkışı)",
            CekSenetDurumu.Karsiliksiz => "Karşılıksız İşaretle",
            _ => alinan ? "İade Edildi (müşteriye geri verildi)" : "İade Edildi (bize geri verildi)"
        };
    }

    private CekSenetDurumu? SeciliDurum => (DurumCombo.SelectedItem as DurumSecenegi)?.Durum;

    private async void HesaplariYukle()
    {
        try
        {
            _hesaplar.Clear();
            var kasalar = await _kasaServisi.KasalariGetirAsync();
            foreach (var k in kasalar)
            {
                _hesaplar.Add(new HesapSecimOge { Id = k.Id, IsKasa = true, Ad = $"Kasa: {k.Ad}" });
            }

            // Çek/senet parası POS, kredi veya vadeli hesaba girmez.
            var bankalar = await _bankaServisi.BankaHesaplariGetirAsync();
            foreach (var b in bankalar.Where(b => b.HesapTuru is BankaHesapTuru.VadesizTL or BankaHesapTuru.VadesizDoviz))
            {
                _hesaplar.Add(new HesapSecimOge { Id = b.Id, IsKasa = false, Ad = $"Banka: {b.Ad} ({b.HesapNo})" });
            }

            FinansHesapCombo.ItemsSource = _hesaplar;
            var varsayilan = _kayit.DurumKodu == CekSenetDurumu.TahsileVerildi ? _hesaplar.FirstOrDefault(h => !h.IsKasa) : null;
            FinansHesapCombo.SelectedItem = varsayilan ?? _hesaplar.FirstOrDefault();
        }
        catch { }
    }

    private void DurumCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (FinansHesapPanel == null) return;

        // Tahsil Edildi veya Ödendi seçilirse Kasa/Banka panelini göster
        FinansHesapPanel.Visibility = SeciliDurum is CekSenetDurumu.TahsilEdildi or CekSenetDurumu.Odendi ? Visibility.Visible : Visibility.Collapsed;
        CiroCariPanel.Visibility = SeciliDurum == CekSenetDurumu.CiroEdildi ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CiroCariSec_Click(object sender, RoutedEventArgs e)
    {
        var pencere = new CariSecimPenceresi(_cariServisi) { Owner = this };
        if (pencere.ShowDialog() == true && pencere.SecilenCari != null)
        {
            _ciroCari = pencere.SecilenCari;
            CiroCariTxt.Text = $"{_ciroCari.Kod} - {_ciroCari.Unvan}";
        }
    }

    private async void Kaydet_Click(object sender, RoutedEventArgs e)
    {
        using var tiklamaKilidi = Masaustu.Yardimcilar.TiklamaKilidi.Al(sender); if (tiklamaKilidi == null) return;
        if (SeciliDurum is not { } yeniDurum)
        {
            MessageBox.Show("Yeni durumu seçiniz.", "Uyarı", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        int? kasaId = null;
        int? bankaHesabiId = null;

        if (yeniDurum == CekSenetDurumu.TahsilEdildi || yeniDurum == CekSenetDurumu.Odendi)
        {
            if (FinansHesapCombo.SelectedItem is HesapSecimOge seciliHesap)
            {
                if (seciliHesap.IsKasa) kasaId = seciliHesap.Id;
                else bankaHesabiId = seciliHesap.Id;
            }
        }

        try
        {
            await _cekSenetServisi.DurumGuncelleAsync(_kayit.Id, yeniDurum, kasaId, bankaHesabiId, AciklamaTxt.Text.Trim(),
                yeniDurum == CekSenetDurumu.CiroEdildi ? _ciroCari?.Id : null);
            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Hata: {ex.Message}", "Hata", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Iptal_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}

public sealed record DurumSecenegi(CekSenetDurumu Durum, string Ad);

public class HesapSecimOge
{
    public int Id { get; set; }
    public bool IsKasa { get; set; }
    public string Ad { get; set; } = string.Empty;
    public override string ToString() => Ad;
}
