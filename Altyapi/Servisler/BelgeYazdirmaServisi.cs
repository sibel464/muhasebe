using System.Diagnostics;
using System.Globalization;
using System.Text;
using EtkiAlani.Modeller.Cari;
using EtkiAlani.Modeller.Fatura;
using EtkiAlani.Modeller.Finans;
using EtkiAlani.Modeller.Ayar;
using EtkiAlani.Modeller.Kurumsal;
using EtkiAlani.Modeller.Ortak;
using Altyapi.Veri;
using Microsoft.EntityFrameworkCore;
using Uygulama.Arayuzler;

namespace Altyapi.Servisler;

public class BelgeYazdirmaServisi : IBelgeYazdirmaServisi
{
    private FirmaBilgisi _firmaBilgisi = new();
    private readonly ISistemAyarlariServisi? _ayarlarServisi;
    private readonly IDbContextFactory<MuhasebeBaglami>? _baglamFabrikasi;
    private readonly IAktifFirmaBaglami? _aktifFirma;

    public BelgeYazdirmaServisi(ISistemAyarlariServisi? ayarlarServisi = null, IDbContextFactory<MuhasebeBaglami>? baglamFabrikasi = null, IAktifFirmaBaglami? aktifFirma = null)
    {
        _ayarlarServisi = ayarlarServisi;
        _baglamFabrikasi = baglamFabrikasi;
        _aktifFirma = aktifFirma;
        if (_baglamFabrikasi == null)
            _ = FirmaBilgisiniYukleAsync();
    }

    private async Task FirmaBilgisiniYukleAsync()
    {
        if (_ayarlarServisi == null)
            return;

        try
        {
            _firmaBilgisi = FirmaBilgisiOlustur(await _ayarlarServisi.AyarlariGetirAsync(), null, true);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Firma bilgileri yüklenemedi: {ex.Message}");
        }
    }

    // Her yazdırmada güncel künye okunur: Ayarlar'da yapılan değişiklik programı kapatıp açmadan belgeye yansır,
    // belge hangi şirketinse o şirketin künyesi basılır.
    public async Task<FirmaBilgisi> FirmaBilgisiGetirAsync(Guid? sirketId = null)
    {
        if (_baglamFabrikasi == null)
            return _firmaBilgisi;
        try
        {
            var id = sirketId is Guid g && g != Guid.Empty ? g
                : _aktifFirma?.SirketId is Guid a && a != Guid.Empty ? a : MuhasebeBaglami.VarsayilanSirketId;
            await using var baglam = await _baglamFabrikasi.CreateDbContextAsync();
            var ayar = await baglam.SistemAyarlari.AsNoTracking().FirstOrDefaultAsync(x => x.Id == 1);
            var sirket = await baglam.Sirketler.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
            return _firmaBilgisi = FirmaBilgisiOlustur(ayar, sirket, id == MuhasebeBaglami.VarsayilanSirketId);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Firma bilgileri yüklenemedi: {ex.Message}");
            return _firmaBilgisi;
        }
    }

    // Varsayılan şirkette künye Ayarlar sayfasından gelir, boş alan şirket kartından tamamlanır. Diğer şirketlerde künye
    // yalnız o şirketin kartıdır (başka şirketin vergi numarası basılmasın). Belge notları ve web sitesi Ayarlar'dandır.
    public static FirmaBilgisi FirmaBilgisiOlustur(SistemAyarlari? ayar, Sirket? sirket, bool varsayilanSirket)
    {
        string Sec(string? ayarDegeri, string? sirketDegeri) =>
            (varsayilanSirket && !string.IsNullOrWhiteSpace(ayarDegeri) ? ayarDegeri : sirketDegeri)?.Trim() ?? string.Empty;
        return new FirmaBilgisi
        {
            FirmaUnvani = Sec(ayar?.FirmaUnvani, sirket?.Unvan),
            VergiDairesi = Sec(ayar?.VergiDairesi, sirket?.VergiDairesi),
            VergiNo = Sec(ayar?.VergiNo, sirket?.VergiNo),
            Telefon = Sec(ayar?.Telefon, sirket?.Telefon),
            Eposta = Sec(ayar?.Eposta, sirket?.Email),
            Adres = Sec(ayar?.Adres, sirket?.Adres),
            Il = Sec(ayar?.Il, sirket?.Il),
            Ilce = Sec(ayar?.Ilce, sirket?.Ilce),
            PostaKodu = Sec(ayar?.PostaKodu, sirket?.PostaKodu),
            MersisNo = varsayilanSirket ? ayar?.MersisNo?.Trim() ?? string.Empty : string.Empty,
            WebSitesi = ayar?.WebSitesi?.Trim() ?? string.Empty,
            BelgeNotu = ayar?.FisFooter?.Trim() ?? string.Empty,
            FaturaNotu = ayar?.FaturaNotu?.Trim() ?? string.Empty,
            IrsaliyeNotu = ayar?.IrsaliyeNotu?.Trim() ?? string.Empty
        };
    }

    // e-belgesi hazırlanmış faturada türü ve ETTN'si basılır; asıl (geçerli) görüntü entegratör/GİB portalındaki belgedir.
    private static string EBelgeSatiri(EtkiAlani.Modeller.Fatura.Fatura fatura) =>
        fatura.Ettn is Guid ettn && fatura.EBelgeTuru != EtkiAlani.Modeller.Fatura.EBelgeTuru.Yok
            ? "<div style='color:#1E293B; font-size:11px; margin-top:4px;'><strong>" +
              (fatura.EBelgeTuru == EtkiAlani.Modeller.Fatura.EBelgeTuru.EArsiv ? "e-Arşiv Fatura" : "e-Fatura") +
              "</strong><br>ETTN: " + ettn.ToString().ToUpperInvariant() + "</div>"
            : string.Empty;

    private static string H(string? metin) => System.Net.WebUtility.HtmlEncode(metin ?? string.Empty);

    // Belge başlığındaki firma künyesi; boş alanlar yazılmaz.
    public static string FirmaKunyesiHtml(FirmaBilgisi f, bool vergiBilgisi = true)
    {
        var satirlar = new List<string>();
        if (!string.IsNullOrWhiteSpace(f.Adres)) satirlar.Add(H(f.Adres));
        var iletisim = new[] { string.IsNullOrWhiteSpace(f.Telefon) ? null : "Tel: " + f.Telefon, f.Eposta }.Where(x => !string.IsNullOrWhiteSpace(x)).Select(H).ToList();
        if (iletisim.Count > 0) satirlar.Add(string.Join(" | ", iletisim));
        if (vergiBilgisi && (!string.IsNullOrWhiteSpace(f.VergiDairesi) || !string.IsNullOrWhiteSpace(f.VergiNo)))
            satirlar.Add("Vergi Dairesi: " + H(f.VergiDairesi) + " - No: " + H(f.VergiNo));
        if (vergiBilgisi && !string.IsNullOrWhiteSpace(f.MersisNo)) satirlar.Add("Mersis No: " + H(f.MersisNo));
        return "<div class='company-title'>" + H(f.FirmaUnvani) + "</div><div class='company-info'>" + string.Join("<br>", satirlar) + "</div>";
    }

    public FirmaBilgisi FirmaBilgisiGetir() => _firmaBilgisi;

    public void FirmaBilgisiGuncelle(FirmaBilgisi bilgi)
    {
        _firmaBilgisi = bilgi ?? new FirmaBilgisi();
    }

    private string GetCommonCss()
    {
        return @"
        @import url('https://fonts.googleapis.com/css2?family=Inter:wght@400;500;600;700&display=swap');
        * { box-sizing: border-box; font-family: 'Inter', -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, sans-serif; }
        body { margin: 0; padding: 24px; color: #1E293B; background: #FFF; font-size: 13px; line-height: 1.5; }
        @media print {
            body { padding: 0; }
            @page { size: A4 portrait; margin: 12mm 15mm; }
            .no-print { display: none !important; }
            thead { display: table-header-group; }
            tfoot { display: table-footer-group; }
            tr { page-break-inside: avoid; }
        }
        .container { max-width: 800px; margin: 0 auto; }
        .header-table { width: 100%; border-collapse: collapse; margin-bottom: 24px; }
        .header-table td { vertical-align: top; }
        .company-title { font-size: 20px; font-weight: 700; color: #0F172A; margin: 0 0 4px 0; }
        .company-info { font-size: 12px; color: #64748B; margin: 0; line-height: 1.4; }
        .doc-title-box { text-align: right; }
        .doc-title { font-size: 22px; font-weight: 800; color: #2563EB; margin: 0 0 6px 0; text-transform: uppercase; letter-spacing: 0.5px; }
        .doc-badge { display: inline-block; padding: 4px 10px; border-radius: 6px; font-size: 11px; font-weight: 700; text-transform: uppercase; }
        .badge-success { background: #DCFCE7; color: #166534; }
        .badge-warning { background: #FEF3C7; color: #92400E; }
        .badge-danger { background: #FEE2E2; color: #991B1B; }
        
        .info-grid { width: 100%; border-collapse: collapse; margin-bottom: 20px; background: #F8FAFC; border: 1px solid #E2E8F0; border-radius: 8px; }
        .info-grid td { padding: 12px 16px; vertical-align: top; width: 50%; font-size: 12px; }
        .info-label { font-weight: 700; color: #475569; margin-bottom: 4px; text-transform: uppercase; font-size: 10px; letter-spacing: 0.5px; }
        .info-value { color: #0F172A; font-size: 13px; }

        .data-table { width: 100%; border-collapse: collapse; margin-bottom: 24px; }
        .data-table th { background: #F1F5F9; color: #475569; font-weight: 600; font-size: 11px; text-transform: uppercase; padding: 10px 12px; border-bottom: 2px solid #CBD5E1; text-align: left; }
        .data-table td { padding: 10px 12px; border-bottom: 1px solid #E2E8F0; font-size: 12px; }
        .data-table tr:nth-child(even) td { background: #F8FAFC; }
        .text-right { text-align: right; }
        .text-center { text-align: center; }

        .totals-table { width: 320px; margin-left: auto; border-collapse: collapse; margin-bottom: 24px; }
        .totals-table td { padding: 6px 12px; font-size: 12px; }
        .totals-table tr.grand-total td { font-size: 15px; font-weight: 700; color: #0F172A; border-top: 2px solid #0F172A; border-bottom: 2px solid #0F172A; padding: 10px 12px; background: #EEF2FF; }

        .footer-note { border-top: 1px solid #E2E8F0; padding-top: 16px; font-size: 11px; color: #64748B; text-align: center; margin-top: 30px; }
        .signature-table { width: 100%; border-collapse: collapse; margin-top: 40px; page-break-inside: avoid; }
        .signature-table td { width: 50%; text-align: center; vertical-align: top; padding: 0 40px; }
        .signature-line { border-top: 1px dashed #94A3B8; margin-top: 50px; padding-top: 6px; font-size: 12px; font-weight: 600; color: #475569; }

        .toolbar { position: fixed; top: 16px; right: 16px; background: #0F172A; padding: 8px 16px; border-radius: 8px; box-shadow: 0 4px 12px rgba(0,0,0,0.15); display: flex; gap: 8px; z-index: 1000; }
        .toolbar button { background: #2563EB; color: #FFF; border: none; padding: 8px 16px; border-radius: 6px; font-weight: 600; font-size: 12px; cursor: pointer; display: flex; align-items: center; gap: 6px; }
        .toolbar button:hover { background: #1D4ED8; }
        ";
    }

    public string FaturaHtmlUret(Fatura fatura, FirmaBilgisi? firma = null)
    {
        var f = firma ?? _firmaBilgisi;
        var turAdi = fatura.Tur == FaturaTuru.Satis ? "SATIŞ FATURASI" : (fatura.Tur == FaturaTuru.Alis ? "ALIŞ FATURASI" : (fatura.Tur == FaturaTuru.SatisIade ? "SATIŞ İADE FATURASI" : "ALIŞ İADE FATURASI"));
        var durumBadge = fatura.Durum == BelgeDurumu.Onaylandi ? "<span class='doc-badge badge-success'>ONAYLANDI</span>" : (fatura.Durum == BelgeDurumu.Taslak ? "<span class='doc-badge badge-warning'>TASLAK</span>" : "<span class='doc-badge badge-danger'>İPTAL</span>");

        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html lang='tr'><head><meta charset='utf-8'><title>Fatura - " + H(fatura.FaturaNo) + "</title><style>" + GetCommonCss() + "</style></head><body>");
        
        // Toolbar
        sb.AppendLine("<div class='toolbar no-print'><button onclick='window.print()'>🖨️ Yazdır / PDF Kaydet</button></div>");

        sb.AppendLine("<div class='container'>");

        // Header Table
        sb.AppendLine("<table class='header-table'><tr>");
        sb.AppendLine("<td>" + FirmaKunyesiHtml(f) + "</td>");
        sb.AppendLine("<td class='doc-title-box'><div class='doc-title'>" + turAdi + "</div><div>" + durumBadge + "</div><div style='margin-top:6px; font-weight:700; color:#1E293B;'>No: " + H(fatura.FaturaNo) + "</div><div style='color:#64748B; font-size:12px;'>Tarih: " + fatura.Tarih.ToString("dd.MM.yyyy") + "</div>" + EBelgeSatiri(fatura) + "</td>");
        sb.AppendLine("</tr></table>");

        // Customer Info Grid
        sb.AppendLine("<table class='info-grid'><tr>");
        sb.AppendLine("<td><div class='info-label'>MÜŞTERİ / CARİ BİLGİLERİ</div><div class='info-value'><strong>" + H(fatura.CariKart?.Unvan ?? "Perakende Müşteri") + "</strong><br>" + H(fatura.CariKart?.Adres ?? "-") + "<br>V.D.: " + H(fatura.CariKart?.VergiDairesi ?? "-") + " / No: " + H(fatura.CariKart?.VergiNo ?? "-") + "<br>Tel: " + H(fatura.CariKart?.Telefon ?? "-") + "</div></td>");
        sb.AppendLine("<td><div class='info-label'>BELGE & SEVK BİLGİLERİ</div><div class='info-value'>Düzenleme Tarihi: <strong>" + fatura.Tarih.ToString("dd.MM.yyyy HH:mm") + "</strong><br>Belge Türü: <strong>" + turAdi + "</strong><br>Açıklama: " + H(string.IsNullOrWhiteSpace(fatura.Aciklama) ? "-" : fatura.Aciklama) + "</div></td>");
        sb.AppendLine("</tr></table>");

        // Line Items Table
        sb.AppendLine("<table class='data-table'><thead><tr>");
        sb.AppendLine("<th style='width:35px;' class='text-center'>#</th><th>ÜRÜN / HİZMET ADI</th><th style='width:70px;' class='text-center'>MİKTAR</th><th style='width:55px;' class='text-center'>BİRİM</th><th style='width:90px;' class='text-right'>B.FİYAT</th><th style='width:55px;' class='text-center'>KDV</th><th style='width:105px;' class='text-right'>TUTAR</th>");
        sb.AppendLine("</tr></thead><tbody>");

        int sira = 1;
        foreach (var k in fatura.Kalemler)
        {
            sb.AppendLine("<tr>");
            sb.AppendLine("<td class='text-center'>" + sira++ + "</td>");
            sb.AppendLine("<td><strong>" + H(k.UrunAd) + "</strong><br><small style='color:#64748B;'>" + H(k.UrunKodu) + "</small></td>");
            sb.AppendLine("<td class='text-center'>" + k.Miktar.ToString("N2") + "</td>");
            sb.AppendLine("<td class='text-center'>" + H(k.Birim) + "</td>");
            sb.AppendLine("<td class='text-right'>" + k.BirimFiyat.ToString("N2") + " ₺</td>");
            sb.AppendLine("<td class='text-center'>%" + k.KdvOrani.ToString("0") + "</td>");
            sb.AppendLine("<td class='text-right'><strong>" + k.SatirToplami.ToString("N2") + " ₺</strong></td>");
            sb.AppendLine("</tr>");
        }
        sb.AppendLine("</tbody></table>");

        // Totals Table
        sb.AppendLine("<table class='totals-table'>");
        sb.AppendLine("<tr><td>Ara Toplam:</td><td class='text-right'>" + fatura.AraToplam.ToString("N2") + " ₺</td></tr>");
        if (fatura.SatirIskontosuToplam > 0 || fatura.GenelIskontoTutari > 0)
        {
            sb.AppendLine("<tr><td>İskonto Toplamı:</td><td class='text-right'>-" + (fatura.SatirIskontosuToplam + fatura.GenelIskontoTutari).ToString("N2") + " ₺</td></tr>");
        }
        sb.AppendLine("<tr><td>Hesaplanan KDV:</td><td class='text-right'>" + fatura.KdvToplam.ToString("N2") + " ₺</td></tr>");
        if (fatura.TevkifatTutari > 0)
        {
            sb.AppendLine("<tr><td>Vergiler Dahil Toplam:</td><td class='text-right'>" + fatura.GenelToplam.ToString("N2") + " ₺</td></tr>");
            sb.AppendLine("<tr><td>KDV Tevkifatı (" + H(fatura.TevkifatKodu) + ", " + (fatura.TevkifatOrani * 10).ToString("0") + "/10):</td><td class='text-right'>-" + fatura.TevkifatTutari.ToString("N2") + " ₺</td></tr>");
            sb.AppendLine("<tr class='grand-total'><td>ÖDENECEK TUTAR:</td><td class='text-right'>" + fatura.OdenecekTutar.ToString("N2") + " ₺</td></tr>");
        }
        else
            sb.AppendLine("<tr class='grand-total'><td>GENEL TOPLAM:</td><td class='text-right'>" + fatura.GenelToplam.ToString("N2") + " ₺</td></tr>");
        sb.AppendLine("</table>");
        sb.AppendLine("<div style='clear:both; font-size:12px; font-weight:600; margin:8px 0 4px;'>" + H(EtkiAlani.Yardimcilar.TutarYazici.Yaziyla(fatura.OdenecekTutar)) + "</div>");

        // Signatures
        sb.AppendLine("<table class='signature-table'><tr>");
        sb.AppendLine("<td><div class='signature-line'>TESLİM EDEN<br><small>" + H(f.FirmaUnvani) + "</small></div></td>");
        sb.AppendLine("<td><div class='signature-line'>TESLİM ALAN<br><small>" + H(fatura.CariKart?.Unvan ?? "Müşteri") + "</small></div></td>");
        sb.AppendLine("</tr></table>");

        // Footer Note
        var faturaNotu = string.IsNullOrWhiteSpace(f.FaturaNotu) ? f.BelgeNotu : f.FaturaNotu;
        sb.AppendLine("<div class='footer-note'>" + H(faturaNotu) + "<br><small>" + (string.IsNullOrWhiteSpace(f.WebSitesi) ? "" : H(f.WebSitesi) + " | ") + "Bu belge bilgisayar çıktısıdır.</small></div>");

        sb.AppendLine("</div></body></html>");
        return sb.ToString();
    }

    // Satış siparişi henüz onaylanmamışsa müşteriye verilen fiyat teklifi (proforma), onaylıysa sipariş formu;
    // alış siparişi tedarikçiye gönderilen satın alma siparişidir. Mali belge değildir.
    public string SiparisHtmlUret(EtkiAlani.Modeller.Siparis.Siparis siparis, FirmaBilgisi? firma = null, int teklifGecerlilikGunu = 15)
    {
        var f = firma ?? _firmaBilgisi;
        var teklif = siparis.SiparisTuru == EtkiAlani.Modeller.Siparis.SiparisTuru.Satis &&
                     siparis.Durum is EtkiAlani.Modeller.Siparis.SiparisDurumu.Taslak or EtkiAlani.Modeller.Siparis.SiparisDurumu.Beklemede;
        var baslik = siparis.SiparisTuru == EtkiAlani.Modeller.Siparis.SiparisTuru.Alis ? "SATIN ALMA SİPARİŞİ" : teklif ? "FİYAT TEKLİFİ" : "SİPARİŞ FORMU";
        var cariEtiket = siparis.SiparisTuru == EtkiAlani.Modeller.Siparis.SiparisTuru.Alis ? "TEDARİKÇİ" : "SAYIN";

        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html lang='tr'><head><meta charset='utf-8'><title>" + baslik + " - " + H(siparis.SiparisNo) + "</title><style>" + GetCommonCss() + "</style></head><body>");
        sb.AppendLine("<div class='toolbar no-print'><button onclick='window.print()'>🖨️ Yazdır / PDF Kaydet</button></div>");
        sb.AppendLine("<div class='container'>");
        sb.AppendLine("<table class='header-table'><tr>");
        sb.AppendLine("<td>" + FirmaKunyesiHtml(f) + "</td>");
        sb.AppendLine("<td class='doc-title-box'><div class='doc-title'>" + baslik + "</div><div style='margin-top:6px; font-weight:700; color:#1E293B;'>No: " + H(siparis.SiparisNo) + "</div><div style='color:#64748B; font-size:12px;'>Tarih: " + siparis.SiparisTarihi.ToString("dd.MM.yyyy") + "</div>" +
                      (teklif ? "<div style='color:#64748B; font-size:12px;'>Geçerlilik: " + siparis.SiparisTarihi.AddDays(teklifGecerlilikGunu).ToString("dd.MM.yyyy") + "</div>" : "") + "</td>");
        sb.AppendLine("</tr></table>");

        var c = siparis.CariKart;
        sb.AppendLine("<table class='info-grid'><tr>");
        sb.AppendLine("<td><div class='info-label'>" + cariEtiket + "</div><div class='info-value'><strong>" + H(c?.Unvan ?? "-") + "</strong><br>" + H(c?.Adres ?? "-") + "<br>V.D.: " + H(c?.VergiDairesi ?? "-") + " / No: " + H(c?.VergiNo ?? c?.TcNo ?? "-") + "<br>Tel: " + H(c?.Telefon ?? "-") + "</div></td>");
        var teslim = siparis.TeslimTarihi is DateTime t ? t.ToString("dd.MM.yyyy") : "-";
        var vade = siparis.VadeTarihi is DateTime v ? v.ToString("dd.MM.yyyy") : "-";
        sb.AppendLine("<td><div class='info-label'>TESLİMAT VE ÖDEME</div><div class='info-value'>Teslim Tarihi: <strong>" + teslim + "</strong><br>Vade: <strong>" + vade + "</strong><br>" +
                      (string.IsNullOrWhiteSpace(siparis.TeslimatAdres) ? "" : "Teslimat: " + H(siparis.TeslimatAdres) + " " + H(siparis.TeslimatIlce) + "/" + H(siparis.TeslimatIl) + "<br>") +
                      "Açıklama: " + H(string.IsNullOrWhiteSpace(siparis.Aciklama) ? "-" : siparis.Aciklama) + "</div></td>");
        sb.AppendLine("</tr></table>");

        sb.AppendLine("<table class='data-table'><thead><tr>");
        sb.AppendLine("<th style='width:35px;' class='text-center'>#</th><th>ÜRÜN / HİZMET ADI</th><th style='width:70px;' class='text-center'>MİKTAR</th><th style='width:55px;' class='text-center'>BİRİM</th><th style='width:90px;' class='text-right'>B.FİYAT</th><th style='width:55px;' class='text-center'>İSK.</th><th style='width:55px;' class='text-center'>KDV</th><th style='width:105px;' class='text-right'>TUTAR</th>");
        sb.AppendLine("</tr></thead><tbody>");
        var sira = 1;
        foreach (var k in siparis.Kalemler.Where(k => !k.Silindi))
        {
            sb.AppendLine("<tr><td class='text-center'>" + sira++ + "</td><td><strong>" + H(k.UrunAdi) + "</strong><br><small style='color:#64748B;'>" + H(k.UrunKodu) + "</small></td>" +
                          "<td class='text-center'>" + k.Miktar.ToString("N2") + "</td><td class='text-center'>" + H(k.Birim) + "</td>" +
                          "<td class='text-right'>" + k.BirimFiyat.ToString("N2") + " ₺</td><td class='text-center'>" + (k.IskontoOrani > 0 ? "%" + k.IskontoOrani.ToString("0.##") : "-") + "</td>" +
                          "<td class='text-center'>%" + k.KdvOrani.ToString("0") + "</td><td class='text-right'><strong>" + k.SatirToplami.ToString("N2") + " ₺</strong></td></tr>");
        }
        sb.AppendLine("</tbody></table>");

        sb.AppendLine("<table class='totals-table'>");
        sb.AppendLine("<tr><td>Brüt Toplam:</td><td class='text-right'>" + siparis.BrutToplam.ToString("N2") + " ₺</td></tr>");
        if (siparis.IskontoToplami > 0)
            sb.AppendLine("<tr><td>İskonto:</td><td class='text-right'>-" + siparis.IskontoToplami.ToString("N2") + " ₺</td></tr>");
        sb.AppendLine("<tr><td>Ara Toplam:</td><td class='text-right'>" + siparis.AraToplam.ToString("N2") + " ₺</td></tr>");
        sb.AppendLine("<tr><td>KDV:</td><td class='text-right'>" + siparis.KdvToplami.ToString("N2") + " ₺</td></tr>");
        sb.AppendLine("<tr class='grand-total'><td>GENEL TOPLAM:</td><td class='text-right'>" + siparis.GenelToplam.ToString("N2") + " ₺</td></tr>");
        sb.AppendLine("</table>");
        sb.AppendLine("<div style='clear:both; font-size:12px; font-weight:600; margin:8px 0 4px;'>" + H(EtkiAlani.Yardimcilar.TutarYazici.Yaziyla(siparis.GenelToplam)) + "</div>");

        if (teklif)
            sb.AppendLine("<div class='footer-note'>Bu teklif " + siparis.SiparisTarihi.AddDays(teklifGecerlilikGunu).ToString("dd.MM.yyyy") + " tarihine kadar geçerlidir. Fiyatlara KDV dahildir. Bu belge fatura yerine geçmez.</div>");
        else
        {
            sb.AppendLine("<table class='signature-table'><tr>");
            sb.AppendLine("<td><div class='signature-line'>HAZIRLAYAN<br><small>" + H(f.FirmaUnvani) + "</small></div></td>");
            sb.AppendLine("<td><div class='signature-line'>ONAYLAYAN<br><small>" + H(c?.Unvan ?? "") + "</small></div></td>");
            sb.AppendLine("</tr></table>");
            sb.AppendLine("<div class='footer-note'>Bu belge fatura yerine geçmez.</div>");
        }
        sb.AppendLine("</div></body></html>");
        return sb.ToString();
    }

    // Raf/ürün etiketleri. A4 düzenleri hazır etiket kâğıtlarına (21'li 63,5×38,1 mm; 40'lı 48,5×25,4 mm),
    // rulo düzeni 50×30 mm etiket yazıcısına göredir. Barkodu olmayan ürüne yalnız ad ve fiyat basılır.
    public string EtiketHtmlUret(IReadOnlyList<UrunEtiketi> etiketler, EtiketDuzeni duzen, FirmaBilgisi? firma = null)
    {
        var f = firma ?? _firmaBilgisi;
        var (genislik, yukseklik, sutun, sayfaKenar, araliK, adPunto, fiyatPunto) = duzen switch
        {
            EtiketDuzeni.A4_40 => (48.5m, 25.4m, 4, "10.7mm 4.75mm", "0mm", 7.5m, 14m),
            EtiketDuzeni.Rulo50x30 => (50m, 30m, 1, "0", "0mm", 8.5m, 16m),
            _ => (63.5m, 38.1m, 3, "15.15mm 7.2mm", "2.5mm", 9.5m, 20m)
        };
        string Mm(decimal d) => d.ToString(CultureInfo.InvariantCulture) + "mm";
        var sayfa = duzen == EtiketDuzeni.Rulo50x30 ? $"size: {Mm(genislik)} {Mm(yukseklik)}; margin: 0;" : "size: A4; margin: 0;";
        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html lang='tr'><head><meta charset='utf-8'><title>Ürün Etiketleri</title><style>");
        sb.AppendLine($"@page {{ {sayfa} }} body {{ margin: 0; font-family: 'Segoe UI', Arial, sans-serif; }}");
        sb.AppendLine(".toolbar { padding: 10px; background: #F1F5F9; } .toolbar button { padding: 8px 14px; font-size: 14px; } @media print { .no-print { display: none; } }");
        sb.AppendLine($".sayfa {{ padding: {sayfaKenar}; display: grid; grid-template-columns: repeat({sutun}, {Mm(genislik)}); column-gap: {araliK}; }}");
        sb.AppendLine($".etiket {{ width: {Mm(genislik)}; height: {Mm(yukseklik)}; box-sizing: border-box; padding: 1.5mm 2mm; overflow: hidden; display: flex; flex-direction: column; page-break-inside: avoid; {(duzen == EtiketDuzeni.Rulo50x30 ? "page-break-after: always;" : "")} }}");
        sb.AppendLine($".firma {{ font-size: 6pt; color: #475569; white-space: nowrap; overflow: hidden; }} .ad {{ font-size: {adPunto.ToString(CultureInfo.InvariantCulture)}pt; font-weight: 700; line-height: 1.15; max-height: 2.3em; overflow: hidden; }}");
        sb.AppendLine($".fiyat {{ font-size: {fiyatPunto.ToString(CultureInfo.InvariantCulture)}pt; font-weight: 800; margin-top: auto; }} .birim {{ font-size: 7pt; font-weight: 400; color: #475569; }}");
        sb.AppendLine(".barkod svg { width: 100%; height: 8mm; display: block; } .barkod div { font-size: 6.5pt; text-align: center; letter-spacing: 1px; } .tarih { font-size: 5.5pt; color: #64748B; }");
        sb.AppendLine("</style></head><body>");
        sb.AppendLine("<div class='toolbar no-print'><button onclick='window.print()'>🖨️ Yazdır</button> Yazdırırken ölçeği %100 (gerçek boyut) seçin, kenar boşluklarını \"Yok\" yapın.</div>");
        sb.AppendLine("<div class='sayfa'>");
        var tarih = DateTime.Now.ToString("dd.MM.yyyy");
        foreach (var e in etiketler)
        {
            sb.Append("<div class='etiket'>");
            if (!string.IsNullOrWhiteSpace(f.FirmaUnvani)) sb.Append("<div class='firma'>" + H(f.FirmaUnvani) + "</div>");
            sb.Append("<div class='ad'>" + H(e.Ad) + "</div>");
            sb.Append("<div class='fiyat'>" + e.KdvDahilFiyat.ToString("N2", new CultureInfo("tr-TR")) + " ₺ <span class='birim'>/ " + H(e.Birim) + " (KDV dahil)</span></div>");
            if (!string.IsNullOrWhiteSpace(e.Barkod))
            {
                string? svg = null;
                try { svg = EtkiAlani.Yardimcilar.BarkodCizici.Svg(e.Barkod); } catch (ArgumentException) { }
                if (svg != null) sb.Append("<div class='barkod'>" + svg + "<div>" + H(e.Barkod) + "</div></div>");
            }
            sb.Append("<div class='tarih'>" + tarih + "</div>");
            sb.AppendLine("</div>");
        }
        sb.AppendLine("</div></body></html>");
        return sb.ToString();
    }

    public async Task<string> EtiketYazdirAsync(IReadOnlyList<UrunEtiketi> etiketler, EtiketDuzeni duzen)
    {
        var html = EtiketHtmlUret(etiketler, duzen, await FirmaBilgisiGetirAsync());
        return await DosyayaKaydetVeAcAsync(html, null, $"Etiketler_{DateTime.Now:yyyyMMddHHmmss}.html");
    }

    public async Task<string> SiparisYazdirAsync(EtkiAlani.Modeller.Siparis.Siparis siparis)
    {
        var html = SiparisHtmlUret(siparis, await FirmaBilgisiGetirAsync(siparis.SirketId));
        return await DosyayaKaydetVeAcAsync(html, null, "Siparis_" + siparis.SiparisNo.Replace(" ", "_").Replace("/", "_") + ".html");
    }

    // Ekstrede bakiye eksi işaretle değil yönüyle yazılır: üstteki "Güncel Bakiye 16,00 (Alacaklı)" ile
    // alttaki "SON BAKİYE -16,00" aynı tutarı iki farklı biçimde gösteriyor, müşteriyi şaşırtıyordu.
    internal static string EkstreBakiyeYazisi(decimal bakiye, bool kisa)
    {
        var yon = bakiye > 0 ? (kisa ? " (B)" : " (Borçlu)") : bakiye < 0 ? (kisa ? " (A)" : " (Alacaklı)") : "";
        return Math.Abs(bakiye).ToString("N2") + " ₺" + yon;
    }

    public string CariEkstreHtmlUret(CariKart cari, List<CariHareket> hareketler, DateTime? baslangic = null, DateTime? bitis = null, FirmaBilgisi? firma = null)
    {
        var f = firma ?? _firmaBilgisi;
        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html lang='tr'><head><meta charset='utf-8'><title>Cari Hesap Ekstresi - " + H(cari.Unvan) + "</title><style>" + GetCommonCss() + "</style></head><body>");
        
        sb.AppendLine("<div class='toolbar no-print'><button onclick='window.print()'>🖨️ Yazdır / PDF Kaydet</button></div>");
        sb.AppendLine("<div class='container'>");

        // Header Table
        sb.AppendLine("<table class='header-table'><tr>");
        sb.AppendLine("<td>" + FirmaKunyesiHtml(f, false) + "</td>");
        sb.AppendLine("<td class='doc-title-box'><div class='doc-title'>CARİ HESAP EKSTRESİ</div><div style='color:#64748B; font-size:12px;'>Rapor Tarihi: " + DateTime.Now.ToString("dd.MM.yyyy HH:mm") + "</div></td>");
        sb.AppendLine("</tr></table>");

        // Info Grid
        sb.AppendLine("<table class='info-grid'><tr>");
        sb.AppendLine("<td><div class='info-label'>CARİ HESAP KÜNYESİ</div><div class='info-value'><strong>" + H(cari.Unvan) + "</strong> (Kod: " + H(cari.Kod) + ")<br>V.D.: " + H(cari.VergiDairesi) + " / No: " + H(cari.VergiNo) + "<br>Tel: " + H(cari.Telefon) + "</div></td>");
        sb.AppendLine("<td><div class='info-label'>FİNANSAL DURUM ÖZETİ</div><div class='info-value'>Toplam Borç: <strong>" + cari.Borc.ToString("N2") + " ₺</strong><br>Toplam Alacak: <strong>" + cari.Alacak.ToString("N2") + " ₺</strong><br>Güncel Bakiye: <strong style='font-size:14px; color:" + (cari.Bakiye > 0 ? "#2563EB" : (cari.Bakiye < 0 ? "#DC2626" : "#16A34A")) + ";'>" + Math.Abs(cari.Bakiye).ToString("N2") + " ₺ " + (cari.Bakiye > 0 ? "(Borçlu)" : (cari.Bakiye < 0 ? "(Alacaklı)" : "(Bakiye Sıfır)")) + "</strong></div></td>");
        sb.AppendLine("</tr></table>");

        // Movements Table
        sb.AppendLine("<table class='data-table'><thead><tr>");
        sb.AppendLine("<th style='width:80px;'>TARİH</th><th style='width:90px;'>İŞLEM TÜRÜ</th><th>AÇIKLAMA</th><th style='width:80px;'>BELGE NO</th><th style='width:95px;' class='text-right'>BORÇ (₺)</th><th style='width:95px;' class='text-right'>ALACAK (₺)</th><th style='width:105px;' class='text-right'>BAKİYE (₺)</th>");
        sb.AppendLine("</tr></thead><tbody>");

        decimal kumuBakiye = 0;
        foreach (var h in hareketler.OrderBy(x => x.Tarih).ThenBy(x => x.Id))
        {
            kumuBakiye += (h.Borc - h.Alacak);
            sb.AppendLine("<tr>");
            sb.AppendLine("<td>" + h.Tarih.ToString("dd.MM.yyyy") + "</td>");
            sb.AppendLine("<td><span style='font-weight:600; font-size:11px;'>" + H(h.HareketTuru.Ad()) + "</span></td>");
            sb.AppendLine("<td>" + H(h.Aciklama) + "</td>");
            sb.AppendLine("<td>" + H(string.IsNullOrWhiteSpace(h.BelgeNo) ? "-" : h.BelgeNo) + "</td>");
            sb.AppendLine("<td class='text-right'>" + (h.Borc > 0 ? h.Borc.ToString("N2") : "-") + "</td>");
            sb.AppendLine("<td class='text-right'>" + (h.Alacak > 0 ? h.Alacak.ToString("N2") : "-") + "</td>");
            sb.AppendLine("<td class='text-right'><strong>" + EkstreBakiyeYazisi(kumuBakiye, kisa: true) + "</strong></td>");
            sb.AppendLine("</tr>");
        }
        sb.AppendLine("</tbody></table>");

        // Totals
        sb.AppendLine("<table class='totals-table'>");
        sb.AppendLine("<tr><td>Toplam Borç:</td><td class='text-right'>" + hareketler.Sum(x => x.Borc).ToString("N2") + " ₺</td></tr>");
        sb.AppendLine("<tr><td>Toplam Alacak:</td><td class='text-right'>" + hareketler.Sum(x => x.Alacak).ToString("N2") + " ₺</td></tr>");
        sb.AppendLine("<tr class='grand-total'><td>SON BAKİYE:</td><td class='text-right'>" + EkstreBakiyeYazisi(kumuBakiye, kisa: false) + "</td></tr>");
        sb.AppendLine("</table>");

        sb.AppendLine("<div class='footer-note'>Bu ekstre ticari kayıtlarımıza göre düzenlenmiştir. Mutabakatsızlık halinde lütfen 7 gün içinde bildiriniz.<br><small>" + H(f.FirmaUnvani) + (string.IsNullOrWhiteSpace(f.Telefon) ? "" : " | " + H(f.Telefon)) + "</small></div>");
        sb.AppendLine("</div></body></html>");
        return sb.ToString();
    }

    public string TahsilatMakbuzuHtmlUret(CariKart cari, decimal tutar, string aciklama, string? belgeNo = null, DateTime? tarih = null, string? kasaBankaAdi = null, FirmaBilgisi? firma = null)
        => MakbuzHtmlUret(cari, tutar, true, aciklama, belgeNo, tarih, kasaBankaAdi, firma);

    public string OdemeMakbuzuHtmlUret(CariKart cari, decimal tutar, string aciklama, string? belgeNo = null, DateTime? tarih = null, string? kasaBankaAdi = null, FirmaBilgisi? firma = null)
        => MakbuzHtmlUret(cari, tutar, false, aciklama, belgeNo, tarih, kasaBankaAdi, firma);

    private string MakbuzHtmlUret(CariKart cari, decimal tutar, bool isTahsilat, string aciklama, string? belgeNo, DateTime? tarih, string? kasaBankaAdi, FirmaBilgisi? firma)
    {
        var f = firma ?? _firmaBilgisi;
        var makbuzBaslik = isTahsilat ? "TAHSİLAT MAKBUZU" : "TEDİYE (ÖDEME) MAKBUZU";
        var islemTarihi = tarih ?? DateTime.Now;

        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html lang='tr'><head><meta charset='utf-8'><title>" + makbuzBaslik + "</title><style>" + GetCommonCss() + "</style></head><body>");
        sb.AppendLine("<div class='toolbar no-print'><button onclick='window.print()'>🖨️ Yazdır / PDF Kaydet</button></div>");
        sb.AppendLine("<div class='container' style='border: 2px solid #E2E8F0; padding: 24px; border-radius: 12px;'>");

        sb.AppendLine("<table class='header-table'><tr>");
        sb.AppendLine("<td>" + FirmaKunyesiHtml(f, false) + "</td>");
        sb.AppendLine("<td class='doc-title-box'><div class='doc-title' style='font-size:18px; color:" + (isTahsilat ? "#16A34A" : "#DC2626") + ";'>" + makbuzBaslik + "</div><div style='font-weight:700;'>No: " + H(string.IsNullOrWhiteSpace(belgeNo) ? "MKB-" + islemTarihi.ToString("yyyyMMddHHmm") : belgeNo) + "</div><div style='color:#64748B;'>Tarih: " + islemTarihi.ToString("dd.MM.yyyy") + "</div></td>");
        sb.AppendLine("</tr></table>");

        sb.AppendLine("<table class='info-grid'><tr>");
        sb.AppendLine("<td><div class='info-label'>" + (isTahsilat ? "ÖDEMEYİ YAPAN (CARİ)" : "ÖDEME YAPILAN (CARİ)") + "</div><div class='info-value'><strong>" + H(cari.Unvan) + "</strong><br>V.D.: " + H(cari.VergiDairesi) + " - " + H(cari.VergiNo) + "<br>Tel: " + H(cari.Telefon) + "</div></td>");
        sb.AppendLine("<td><div class='info-label'>ÖDEME VE HESAP KANALI</div><div class='info-value'>Kanal: <strong>" + H(kasaBankaAdi ?? "Nakit Kasa") + "</strong><br>İşlem Türü: <strong>" + (isTahsilat ? "Tahsilat" : "Ödeme") + "</strong><br>Açıklama: " + H(aciklama) + "</div></td>");
        sb.AppendLine("</tr></table>");

        // Amount Box
        sb.AppendLine("<div style='background:#EEF2FF; border: 1px solid #C7D2FE; border-radius:8px; padding:20px; text-align:center; margin-bottom:30px;'>");
        sb.AppendLine("<div style='font-size:12px; font-weight:700; color:#4338CA; text-transform:uppercase;'>İŞLEM TUTARI</div>");
        sb.AppendLine("<div style='font-size:28px; font-weight:800; color:#1E1B4B; margin:6px 0;'>" + tutar.ToString("N2") + " ₺</div>");
        sb.AppendLine("<div style='font-size:13px; font-weight:600; color:#312E81;'>" + H(EtkiAlani.Yardimcilar.TutarYazici.Yaziyla(tutar)) + "</div>");
        sb.AppendLine("</div>");

        // Signatures
        sb.AppendLine("<table class='signature-table'><tr>");
        sb.AppendLine("<td><div class='signature-line'>TESLİM EDEN<br><small>" + H(isTahsilat ? cari.Unvan : f.FirmaUnvani) + "</small></div></td>");
        sb.AppendLine("<td><div class='signature-line'>TESLİM ALAN<br><small>" + H(isTahsilat ? f.FirmaUnvani : cari.Unvan) + "</small></div></td>");
        sb.AppendLine("</tr></table>");

        sb.AppendLine("<div class='footer-note' style='margin-top:20px;'>" + H(f.BelgeNotu) + "</div>");
        sb.AppendLine("</div></body></html>");
        return sb.ToString();
    }

    public string KasaHareketDokumuHtmlUret(List<KasaHareketi> hareketler, decimal toplamBakiye, DateTime? baslangic = null, DateTime? bitis = null, FirmaBilgisi? firma = null)
    {
        var f = firma ?? _firmaBilgisi;
        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html lang='tr'><head><meta charset='utf-8'><title>Kasa Hareket Dökümü</title><style>" + GetCommonCss() + "</style></head><body>");
        sb.AppendLine("<div class='toolbar no-print'><button onclick='window.print()'>🖨️ Yazdır / PDF Kaydet</button></div>");
        sb.AppendLine("<div class='container'>");

        sb.AppendLine("<table class='header-table'><tr>");
        sb.AppendLine("<td>" + FirmaKunyesiHtml(f, false) + "</td>");
        sb.AppendLine("<td class='doc-title-box'><div class='doc-title'>KASA HAREKET DÖKÜMÜ</div><div style='color:#64748B;'>Rapor Tarihi: " + DateTime.Now.ToString("dd.MM.yyyy HH:mm") + "</div></td>");
        sb.AppendLine("</tr></table>");

        sb.AppendLine("<table class='data-table'><thead><tr>");
        sb.AppendLine("<th>TARİH</th><th>TÜR</th><th>AÇIKLAMA</th><th>BELGE</th><th class='text-right'>GELİR (₺)</th><th class='text-right'>GİDER (₺)</th>");
        sb.AppendLine("</tr></thead><tbody>");

        foreach (var h in hareketler.OrderByDescending(x => x.Tarih))
        {
            sb.AppendLine("<tr>");
            sb.AppendLine("<td>" + h.Tarih.ToString("dd.MM.yyyy") + "</td>");
            sb.AppendLine("<td><span class='doc-badge " + (h.Tur == HareketTuru.Gelir ? "badge-success" : "badge-danger") + "'>" + h.Tur + "</span></td>");
            sb.AppendLine("<td>" + H(h.Aciklama) + "</td>");
            sb.AppendLine("<td>" + H(h.Belge ?? "-") + "</td>");
            sb.AppendLine("<td class='text-right'>" + (h.Tur == HareketTuru.Gelir ? h.Tutar.ToString("N2") + " ₺" : "-") + "</td>");
            sb.AppendLine("<td class='text-right'>" + (h.Tur == HareketTuru.Gider ? h.Tutar.ToString("N2") + " ₺" : "-") + "</td>");
            sb.AppendLine("</tr>");
        }
        sb.AppendLine("</tbody></table>");

        sb.AppendLine("<table class='totals-table'>");
        sb.AppendLine("<tr><td>Toplam Gelir:</td><td class='text-right'>" + hareketler.Where(x => x.Tur == HareketTuru.Gelir).Sum(x => x.Tutar).ToString("N2") + " ₺</td></tr>");
        sb.AppendLine("<tr><td>Toplam Gider:</td><td class='text-right'>" + hareketler.Where(x => x.Tur == HareketTuru.Gider).Sum(x => x.Tutar).ToString("N2") + " ₺</td></tr>");
        sb.AppendLine("<tr class='grand-total'><td>KASA MEVCUDU:</td><td class='text-right'>" + toplamBakiye.ToString("N2") + " ₺</td></tr>");
        sb.AppendLine("</table>");

        sb.AppendLine("</div></body></html>");
        return sb.ToString();
    }

    public string BankaHareketDokumuHtmlUret(List<BankaHareketi> hareketler, decimal toplamBakiye, string? bankaAdi = null, DateTime? baslangic = null, DateTime? bitis = null, FirmaBilgisi? firma = null)
    {
        var f = firma ?? _firmaBilgisi;
        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html lang='tr'><head><meta charset='utf-8'><title>Banka Hareket Dökümü</title><style>" + GetCommonCss() + "</style></head><body>");
        sb.AppendLine("<div class='toolbar no-print'><button onclick='window.print()'>🖨️ Yazdır / PDF Kaydet</button></div>");
        sb.AppendLine("<div class='container'>");

        sb.AppendLine("<table class='header-table'><tr>");
        sb.AppendLine("<td><div class='company-title'>" + H(f.FirmaUnvani) + "</div><div class='company-info'>" + H(bankaAdi ?? "Tüm Bankalar") + " Hesap Dökümü</div></td>");
        sb.AppendLine("<td class='doc-title-box'><div class='doc-title'>BANKA HAREKET DÖKÜMÜ</div><div style='color:#64748B;'>Rapor Tarihi: " + DateTime.Now.ToString("dd.MM.yyyy HH:mm") + "</div></td>");
        sb.AppendLine("</tr></table>");

        sb.AppendLine("<table class='data-table'><thead><tr>");
        sb.AppendLine("<th>TARİH</th><th>BANKA / HESAP</th><th>TÜR</th><th>AÇIKLAMA</th><th class='text-right'>GELEN (₺)</th><th class='text-right'>GİDEN (₺)</th>");
        sb.AppendLine("</tr></thead><tbody>");

        foreach (var h in hareketler.OrderByDescending(x => x.Tarih))
        {
            sb.AppendLine("<tr>");
            sb.AppendLine("<td>" + h.Tarih.ToString("dd.MM.yyyy") + "</td>");
            sb.AppendLine("<td><strong>" + H(h.BankaAdi ?? "Banka") + "</strong><br><small>" + H(h.HesapNo ?? "-") + "</small></td>");
            sb.AppendLine("<td><span class='doc-badge " + (h.Tur == HareketTuru.Gelir ? "badge-success" : "badge-danger") + "'>" + (h.Tur == HareketTuru.Gelir ? "Gelen EFT" : "Giden EFT") + "</span></td>");
            sb.AppendLine("<td>" + H(h.Aciklama) + "</td>");
            sb.AppendLine("<td class='text-right'>" + (h.Tur == HareketTuru.Gelir ? h.Tutar.ToString("N2") + " ₺" : "-") + "</td>");
            sb.AppendLine("<td class='text-right'>" + (h.Tur == HareketTuru.Gider ? h.Tutar.ToString("N2") + " ₺" : "-") + "</td>");
            sb.AppendLine("</tr>");
        }
        sb.AppendLine("</tbody></table>");

        sb.AppendLine("<table class='totals-table'>");
        sb.AppendLine("<tr><td>Toplam Gelen:</td><td class='text-right'>" + hareketler.Where(x => x.Tur == HareketTuru.Gelir).Sum(x => x.Tutar).ToString("N2") + " ₺</td></tr>");
        sb.AppendLine("<tr><td>Toplam Giden:</td><td class='text-right'>" + hareketler.Where(x => x.Tur == HareketTuru.Gider).Sum(x => x.Tutar).ToString("N2") + " ₺</td></tr>");
        sb.AppendLine("<tr class='grand-total'><td>BANKA MEVCUDU:</td><td class='text-right'>" + toplamBakiye.ToString("N2") + " ₺</td></tr>");
        sb.AppendLine("</table>");

        sb.AppendLine("</div></body></html>");
        return sb.ToString();
    }

    public async Task<string> FaturaYazdirAsync(Fatura fatura, string? dosyaYolu = null, FirmaBilgisi? firma = null)
    {
        var html = FaturaHtmlUret(fatura, firma ?? await FirmaBilgisiGetirAsync(fatura.SirketId));
        var dosyaAdi = "Fatura_" + fatura.FaturaNo.Replace(" ", "_").Replace("/", "_") + ".html";
        return await DosyayaKaydetVeAcAsync(html, dosyaYolu, dosyaAdi);
    }

    public async Task<string> CariEkstreYazdirAsync(CariKart cari, List<CariHareket> hareketler, string? dosyaYolu = null, DateTime? baslangic = null, DateTime? bitis = null, FirmaBilgisi? firma = null)
    {
        var html = CariEkstreHtmlUret(cari, hareketler, baslangic, bitis, firma ?? await FirmaBilgisiGetirAsync(cari.SirketId));
        var dosyaAdi = "CariEkstre_" + cari.Kod.Replace(" ", "_") + ".html";
        return await DosyayaKaydetVeAcAsync(html, dosyaYolu, dosyaAdi);
    }

    // Cari bakiye mutabakat mektubu: verilen tarih itibarıyla bakiye ve istenirse o ayın Ba-Bs tutarları; karşı taraf
    // mutabık olup olmadığını işaretleyip kaşe/imza ile geri gönderir.
    public string MutabakatMektubuHtmlUret(CariKart cari, DateTime tarih, decimal bakiye, IReadOnlyList<Uygulama.Dto.Rapor.BaBsKalemiDto>? baBs = null, FirmaBilgisi? firma = null)
    {
        var f = firma ?? _firmaBilgisi;
        var tr = new CultureInfo("tr-TR");
        var yon = bakiye > 0 ? "BORÇ" : bakiye < 0 ? "ALACAK" : null;
        var cariKunye = new List<string> { "<strong>" + H(cari.Unvan) + "</strong>" };
        if (!string.IsNullOrWhiteSpace(cari.Adres)) cariKunye.Add(H(cari.Adres));
        var ilIlce = string.Join(" / ", new[] { cari.Ilce, cari.Il }.Where(x => !string.IsNullOrWhiteSpace(x)));
        if (ilIlce.Length > 0) cariKunye.Add(H(ilIlce));
        var vkn = !string.IsNullOrWhiteSpace(cari.VergiNo) ? cari.VergiNo : cari.TcNo;
        if (!string.IsNullOrWhiteSpace(cari.VergiDairesi) || !string.IsNullOrWhiteSpace(vkn))
            cariKunye.Add("Vergi Dairesi: " + H(cari.VergiDairesi) + " - No: " + H(vkn));

        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html lang='tr'><head><meta charset='utf-8'><title>Mutabakat Mektubu - " + H(cari.Unvan) + "</title><style>" + GetCommonCss() +
            " .mektup p { font-size: 13px; line-height: 1.7; margin: 0 0 12px 0; } .bakiye-kutu { border: 2px solid #2563EB; border-radius: 8px; padding: 14px 18px; margin: 16px 0; font-size: 16px; text-align: center; }" +
            " .cevap { border: 1px solid #CBD5E1; border-radius: 8px; padding: 16px 18px; margin-top: 24px; page-break-inside: avoid; } .kutu { display: inline-block; width: 14px; height: 14px; border: 1.5px solid #334155; vertical-align: middle; margin-right: 8px; }</style></head><body>");
        sb.AppendLine("<div class='toolbar no-print'><button onclick='window.print()'>🖨️ Yazdır / PDF Kaydet</button></div>");
        sb.AppendLine("<div class='container mektup'>");
        sb.AppendLine("<table class='header-table'><tr><td>" + FirmaKunyesiHtml(f) + "</td>");
        sb.AppendLine("<td class='doc-title-box'><div class='doc-title'>Mutabakat Mektubu</div><div style='color:#64748B; font-size:12px;'>Tarih: " + DateTime.Now.ToString("dd.MM.yyyy", tr) + "</div></td></tr></table>");
        sb.AppendLine("<table class='info-grid'><tr><td><div class='info-label'>Sayın</div><div class='info-value'>" + string.Join("<br>", cariKunye) + "</div></td>");
        sb.AppendLine("<td><div class='info-label'>Hesap</div><div class='info-value'>Cari kod: " + H(cari.Kod) + "<br>Mutabakat tarihi: <strong>" + tarih.ToString("dd.MM.yyyy", tr) + "</strong></div></td></tr></table>");

        sb.AppendLine("<p>Firmamız kayıtlarına göre cari hesabınız <strong>" + tarih.ToString("dd.MM.yyyy", tr) + "</strong> tarihi itibarıyla aşağıdaki bakiyeyi vermektedir:</p>");
        sb.AppendLine("<div class='bakiye-kutu'><strong>" + Math.Abs(bakiye).ToString("N2", tr) + " TL</strong> " + (yon == null ? "(bakiye yoktur)" : "<strong>" + yon + "</strong> bakiyesi") +
            "<div style='font-size:12px; color:#475569; margin-top:4px;'>" + H(EtkiAlani.Yardimcilar.TutarYazici.Yaziyla(Math.Abs(bakiye))) + "</div></div>");
        sb.AppendLine("<p>Kayıtlarınızla karşılaştırarak mutabık olup olmadığınızı aşağıdaki bölümü doldurup kaşe ve imzanızla en geç 15 gün içinde tarafımıza iletmenizi rica ederiz. " +
            "Mutabık olmamanız halinde hesap ekstrenizi de göndermeniz farkın kısa sürede bulunmasını sağlayacaktır.</p>");

        if (baBs is { Count: > 0 })
        {
            // Bizim Bs'miz karşı tarafın Ba'sıdır; karşı taraf kendi formunu bu tabloya göre kontrol eder.
            sb.AppendLine("<p style='margin-top:18px;'><strong>Form Ba-Bs mutabakatı</strong> (KDV hariç, küsuratsız):</p>");
            sb.AppendLine("<table class='data-table'><thead><tr><th>Dönem</th><th>Açıklama</th><th>Bizim formumuz</th><th>Sizin formunuz</th><th class='text-right'>Belge sayısı</th><th class='text-right'>Tutar (TL)</th></tr></thead><tbody>");
            foreach (var k in baBs.OrderBy(x => x.Yil).ThenBy(x => x.Ay).ThenByDescending(x => x.Form))
            {
                var bs = k.Form == "Bs";
                sb.AppendLine("<tr><td>" + H(k.Donem) + "</td><td>" + (bs ? "Size düzenlediğimiz faturalar" : "Sizden aldığımız faturalar") + "</td><td>" + (bs ? "Bs" : "Ba") + "</td><td>" + (bs ? "Ba" : "Bs") +
                    "</td><td class='text-right'>" + k.BelgeSayisi + "</td><td class='text-right'>" + k.Tutar.ToString("N0", tr) + "</td></tr>");
            }
            sb.AppendLine("</tbody></table>");
        }

        sb.AppendLine("<div class='cevap'><div class='info-label' style='margin-bottom:10px;'>Cevap bölümü (" + H(cari.Unvan) + " tarafından doldurulacaktır)</div>");
        sb.AppendLine("<p><span class='kutu'></span>Yukarıdaki bakiye ile <strong>mutabıkız</strong>.</p>");
        sb.AppendLine("<p><span class='kutu'></span><strong>Mutabık değiliz.</strong> Kayıtlarımıza göre bakiye: ______________________ TL &nbsp; borç / alacak</p>");
        sb.AppendLine("<table class='signature-table'><tr><td><div class='signature-line'>" + H(f.FirmaUnvani) + "<br><span style='font-weight:400;'>Kaşe / İmza</span></div></td>" +
            "<td><div class='signature-line'>" + H(cari.Unvan) + "<br><span style='font-weight:400;'>Tarih / Kaşe / İmza</span></div></td></tr></table></div>");
        var iletisim = string.Join(" | ", new[] { f.Telefon, f.Eposta }.Where(x => !string.IsNullOrWhiteSpace(x)).Select(H));
        sb.AppendLine("<div class='footer-note'>Cevabınızı " + (iletisim.Length > 0 ? iletisim + " üzerinden " : "") + "iletebilirsiniz. Bu mektup ticari defter kayıtlarımıza göre düzenlenmiştir.</div>");
        sb.AppendLine("</div></body></html>");
        return sb.ToString();
    }

    public async Task<string> MutabakatMektubuYazdirAsync(CariKart cari, DateTime tarih, decimal bakiye, IReadOnlyList<Uygulama.Dto.Rapor.BaBsKalemiDto>? baBs = null, FirmaBilgisi? firma = null)
    {
        var html = MutabakatMektubuHtmlUret(cari, tarih, bakiye, baBs, firma ?? await FirmaBilgisiGetirAsync(cari.SirketId));
        var guvenliKod = string.Concat(cari.Kod.Select(c => char.IsLetterOrDigit(c) ? c : '_'));
        return await DosyayaKaydetVeAcAsync(html, null, $"Mutabakat_{guvenliKod}_{tarih:yyyyMMdd}.html");
    }

    public async Task<string> MakbuzYazdirAsync(CariKart cari, decimal tutar, bool isTahsilat, string aciklama, string? dosyaYolu = null, string? belgeNo = null, DateTime? tarih = null, string? kasaBankaAdi = null, FirmaBilgisi? firma = null)
    {
        var html = MakbuzHtmlUret(cari, tutar, isTahsilat, aciklama, belgeNo, tarih, kasaBankaAdi, firma ?? await FirmaBilgisiGetirAsync(cari.SirketId));
        var dosyaAdi = (isTahsilat ? "TahsilatMakbuzu_" : "OdemeMakbuzu_") + (belgeNo ?? DateTime.Now.ToString("yyyyMMddHHmm")) + ".html";
        return await DosyayaKaydetVeAcAsync(html, dosyaYolu, dosyaAdi);
    }

    public async Task<string> KasaDokumuYazdirAsync(List<KasaHareketi> hareketler, decimal toplamBakiye, string? dosyaYolu = null, DateTime? baslangic = null, DateTime? bitis = null, FirmaBilgisi? firma = null)
    {
        var html = KasaHareketDokumuHtmlUret(hareketler, toplamBakiye, baslangic, bitis, firma ?? await FirmaBilgisiGetirAsync());
        var dosyaAdi = "KasaDokumu_" + DateTime.Now.ToString("yyyyMMdd") + ".html";
        return await DosyayaKaydetVeAcAsync(html, dosyaYolu, dosyaAdi);
    }

    public async Task<string> BankaDokumuYazdirAsync(List<BankaHareketi> hareketler, decimal toplamBakiye, string? dosyaYolu = null, string? bankaAdi = null, DateTime? baslangic = null, DateTime? bitis = null, FirmaBilgisi? firma = null)
    {
        var html = BankaHareketDokumuHtmlUret(hareketler, toplamBakiye, bankaAdi, baslangic, bitis, firma ?? await FirmaBilgisiGetirAsync());
        var dosyaAdi = "BankaDokumu_" + (bankaAdi ?? "Genel") + "_" + DateTime.Now.ToString("yyyyMMdd") + ".html";
        return await DosyayaKaydetVeAcAsync(html, dosyaYolu, dosyaAdi);
    }

    public string HesapEkstresiHtmlUret(HesapEkstresiBelgesi belge, FirmaBilgisi? firma = null)
    {
        var f = firma ?? _firmaBilgisi;
        var donem = belge.Baslangic is DateTime b && belge.Bitis is DateTime s
            ? (b.Date == s.Date ? b.ToString("dd.MM.yyyy") : $"{b:dd.MM.yyyy} - {s:dd.MM.yyyy}")
            : belge.Baslangic is DateTime b2 ? $"{b2:dd.MM.yyyy} ve sonrası" : belge.Bitis is DateTime s2 ? $"{s2:dd.MM.yyyy} ve öncesi" : "Tüm hareketler";
        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html lang='tr'><head><meta charset='utf-8'><title>" + H(belge.Baslik) + "</title><style>" + GetCommonCss() + "</style></head><body>");
        sb.AppendLine("<div class='toolbar no-print'><button onclick='window.print()'>🖨️ Yazdır / PDF Kaydet</button></div>");
        sb.AppendLine("<div class='container'>");
        sb.AppendLine("<table class='header-table'><tr>");
        sb.AppendLine("<td><div class='company-title'>" + H(f.FirmaUnvani) + "</div><div class='company-info'>" + H(belge.HesapAdi) + "<br>Dönem: " + donem + "</div></td>");
        sb.AppendLine("<td class='doc-title-box'><div class='doc-title'>" + H(belge.Baslik.ToUpper(new System.Globalization.CultureInfo("tr-TR"))) + "</div><div style='color:#64748B;'>Rapor Tarihi: " + DateTime.Now.ToString("dd.MM.yyyy HH:mm") + "</div></td>");
        sb.AppendLine("</tr></table>");

        sb.AppendLine("<table class='data-table'><thead><tr>");
        sb.AppendLine("<th>TARİH</th><th>FİŞ NO</th><th>TÜR</th><th>CARİ</th><th>AÇIKLAMA</th><th class='text-right'>GİRİŞ (₺)</th><th class='text-right'>ÇIKIŞ (₺)</th><th class='text-right'>BAKİYE (₺)</th>");
        sb.AppendLine("</tr></thead><tbody>");
        sb.AppendLine("<tr><td colspan='7'><strong>Devreden Bakiye</strong></td><td class='text-right'><strong>" + belge.Devir.ToString("N2") + "</strong></td></tr>");
        foreach (var r in belge.Satirlar)
        {
            sb.AppendLine("<tr><td>" + r.Tarih.ToString("dd.MM.yyyy HH:mm") + "</td><td>" + H(r.FisNo) + "</td><td>" + H(r.Tur) + "</td><td>" + H(r.Cari) + "</td><td>" + H(r.Aciklama) + "</td>" +
                "<td class='text-right'>" + (r.Giris > 0 ? r.Giris.ToString("N2") : "-") + "</td>" +
                "<td class='text-right'>" + (r.Cikis > 0 ? r.Cikis.ToString("N2") : "-") + "</td>" +
                "<td class='text-right'>" + r.Bakiye.ToString("N2") + "</td></tr>");
        }
        sb.AppendLine("</tbody></table>");

        sb.AppendLine("<table class='totals-table'>");
        sb.AppendLine("<tr><td>Devreden Bakiye:</td><td class='text-right'>" + belge.Devir.ToString("N2") + " ₺</td></tr>");
        sb.AppendLine("<tr><td>Toplam Giriş (" + belge.Satirlar.Count(x => x.Giris > 0) + " işlem):</td><td class='text-right'>" + belge.ToplamGiris.ToString("N2") + " ₺</td></tr>");
        sb.AppendLine("<tr><td>Toplam Çıkış (" + belge.Satirlar.Count(x => x.Cikis > 0) + " işlem):</td><td class='text-right'>" + belge.ToplamCikis.ToString("N2") + " ₺</td></tr>");
        sb.AppendLine("<tr class='grand-total'><td>DÖNEM SONU BAKİYE:</td><td class='text-right'>" + belge.Kapanis.ToString("N2") + " ₺</td></tr>");
        sb.AppendLine("</table>");
        sb.AppendLine("<p style='color:#64748B;font-size:11px;margin-top:16px;'>İptal edilen işlemler ve iptal ters kayıtları birbirini götürdüğü için ekstrede gösterilmez.</p>");
        sb.AppendLine("</div></body></html>");
        return sb.ToString();
    }

    public async Task<string> HesapEkstresiYazdirAsync(HesapEkstresiBelgesi belge, FirmaBilgisi? firma = null)
    {
        var html = HesapEkstresiHtmlUret(belge, firma ?? await FirmaBilgisiGetirAsync());
        var guvenliAd = string.Concat(belge.HesapAdi.Select(c => char.IsLetterOrDigit(c) ? c : '_'));
        var dosyaAdi = $"{(belge.Baslik.StartsWith("Gün Sonu") ? "GunSonu" : "Ekstre")}_{guvenliAd}_{DateTime.Now:yyyyMMddHHmm}.html";
        return await DosyayaKaydetVeAcAsync(html, null, dosyaAdi);
    }

    // Ücret pusulası: tutarlar tahakkuk kaydındandır (program bordro hesaplamaz). Personel imzalayıp teslim alır.
    public string MaasPusulasiHtmlUret(int yil, int ay, IReadOnlyList<Uygulama.Dto.Muhasebe.MaasTahakkukSatiriDto> satirlar, FirmaBilgisi? firma = null)
    {
        var f = firma ?? _firmaBilgisi;
        var tr = new CultureInfo("tr-TR");
        var donemAdi = tr.DateTimeFormat.GetMonthName(ay) + " " + yil;
        string T(decimal d) => d.ToString("N2", tr);
        string Satir(string ad, decimal tutar, bool kalin = false) =>
            "<tr" + (kalin ? " style='font-weight:700;'" : "") + "><td>" + ad + "</td><td class='text-right'>" + T(tutar) + "</td></tr>";

        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html lang='tr'><head><meta charset='utf-8'><title>Ücret Pusulası - " + H(donemAdi) + "</title><style>" + GetCommonCss() +
            " .pusula { page-break-after: always; } .pusula:last-child { page-break-after: auto; } @media screen { .pusula + .pusula { margin-top: 32px; padding-top: 32px; border-top: 2px dashed #CBD5E1; } } .ikili { width: 100%; border-collapse: collapse; } .ikili > tbody > tr > td { width: 50%; vertical-align: top; padding: 0 8px; }" +
            " .ikili .data-table td, .ikili .data-table th { padding: 7px 10px; }</style></head><body>");
        sb.AppendLine("<div class='toolbar no-print'><button onclick='window.print()'>🖨️ Yazdır / PDF Kaydet</button></div>");
        foreach (var s in satirlar.OrderBy(x => x.AdSoyad, StringComparer.Create(tr, true)))
        {
            sb.AppendLine("<div class='container pusula'>");
            sb.AppendLine("<table class='header-table'><tr><td>" + FirmaKunyesiHtml(f) + "</td>");
            sb.AppendLine("<td class='doc-title-box'><div class='doc-title'>Ücret Pusulası</div><div style='font-weight:700;'>" + H(donemAdi) + "</div>" +
                "<div style='color:#64748B; font-size:12px;'>Dönem: 01." + ay.ToString("00") + "." + yil + " - " + DateTime.DaysInMonth(yil, ay) + "." + ay.ToString("00") + "." + yil + "</div></td></tr></table>");

            var kimlik = new List<string> { "<strong>" + H(s.AdSoyad) + "</strong>" };
            if (!string.IsNullOrWhiteSpace(s.TcKimlikNo)) kimlik.Add("T.C. Kimlik No: " + H(s.TcKimlikNo));
            if (!string.IsNullOrWhiteSpace(s.Gorev)) kimlik.Add("Görev: " + H(s.Gorev));
            var kart = new List<string> { "Sicil / Kod: " + H(s.Kod) };
            if (s.IseGirisTarihi is DateTime giris) kart.Add("İşe giriş: " + giris.ToString("dd.MM.yyyy", tr));
            if (!string.IsNullOrWhiteSpace(s.Iban)) kart.Add("IBAN: " + H(s.Iban));
            sb.AppendLine("<table class='info-grid'><tr><td><div class='info-label'>Personel</div><div class='info-value'>" + string.Join("<br>", kimlik) + "</div></td>");
            sb.AppendLine("<td><div class='info-label'>Kart</div><div class='info-value'>" + string.Join("<br>", kart) + "</div></td></tr></table>");

            sb.AppendLine("<table class='ikili'><tr><td>");
            sb.AppendLine("<table class='data-table'><thead><tr><th>Kazanç ve kesintiler</th><th class='text-right'>Tutar (TL)</th></tr></thead><tbody>");
            sb.AppendLine(Satir("Brüt ücret", s.BrutUcret, true));
            sb.AppendLine(Satir("SGK primi işçi payı", s.SgkIsciPayi));
            sb.AppendLine(Satir("İşsizlik sigortası işçi payı", s.IssizlikIsciPayi));
            sb.AppendLine(Satir("Gelir vergisi", s.GelirVergisi));
            sb.AppendLine(Satir("Damga vergisi", s.DamgaVergisi));
            sb.AppendLine(Satir("Toplam yasal kesinti", s.BrutUcret - s.NetUcret, true));
            sb.AppendLine(Satir("Net ücret", s.NetUcret, true));
            sb.AppendLine("</tbody></table></td><td>");
            sb.AppendLine("<table class='data-table'><thead><tr><th>İşveren payları (bilgi)</th><th class='text-right'>Tutar (TL)</th></tr></thead><tbody>");
            sb.AppendLine(Satir("SGK primi işveren payı", s.SgkIsverenPayi));
            sb.AppendLine(Satir("İşsizlik sigortası işveren payı", s.IssizlikIsverenPayi));
            sb.AppendLine(Satir("Toplam işveren maliyeti", s.IsverenMaliyeti, true));
            sb.AppendLine("</tbody></table>");
            if (s.AvansKesintisi > 0)
                sb.AppendLine("<table class='data-table'><tbody>" + Satir("Net ücret", s.NetUcret) + Satir("Mahsup edilen avans", -s.AvansKesintisi) + "</tbody></table>");
            sb.AppendLine("</td></tr></table>");

            sb.AppendLine("<div style='background:#EEF2FF; border:1px solid #C7D2FE; border-radius:8px; padding:16px; text-align:center; margin:8px 0 20px 0;'>");
            sb.AppendLine("<div style='font-size:12px; font-weight:700; color:#4338CA; text-transform:uppercase;'>Ödenecek net tutar</div>");
            sb.AppendLine("<div style='font-size:24px; font-weight:800; color:#1E1B4B; margin:4px 0;'>" + T(s.OdenecekNet) + " ₺</div>");
            sb.AppendLine("<div style='font-size:12px; font-weight:600; color:#312E81;'>" + H(EtkiAlani.Yardimcilar.TutarYazici.Yaziyla(s.OdenecekNet)) + "</div></div>");

            sb.AppendLine("<p style='font-size:12px; color:#334155;'>" + H(donemAdi) + " dönemine ait yukarıdaki ücretimi eksiksiz aldım.</p>");
            sb.AppendLine("<table class='signature-table'><tr><td><div class='signature-line'>" + H(f.FirmaUnvani) + "<br><span style='font-weight:400;'>Kaşe / İmza</span></div></td>" +
                "<td><div class='signature-line'>" + H(s.AdSoyad) + "<br><span style='font-weight:400;'>Tarih / İmza</span></div></td></tr></table>");
            sb.AppendLine("<div class='footer-note'>Bu pusula muhasebe kayıtlarındaki maaş tahakkukundan düzenlenmiştir. Resmi ücret bordrosu mali müşavirinizin düzenlediği bordrodur.</div>");
            sb.AppendLine("</div>");
        }
        sb.AppendLine("</body></html>");
        return sb.ToString();
    }

    public async Task<string> MaasPusulasiYazdirAsync(int yil, int ay, IReadOnlyList<Uygulama.Dto.Muhasebe.MaasTahakkukSatiriDto> satirlar)
    {
        var html = MaasPusulasiHtmlUret(yil, ay, satirlar, await FirmaBilgisiGetirAsync());
        return await DosyayaKaydetVeAcAsync(html, null, $"MaasPusulasi_{yil}_{ay:00}.html");
    }

    // VUK 234/235: belgeyi düzenleyen işletme ile satıcı imzalar; asıl satıcıya verilir, suret işletmede kalır.
    public string GiderPusulasiHtmlUret(EtkiAlani.Modeller.Muhasebe.GiderPusulasi belge, FirmaBilgisi? firma = null)
    {
        var f = firma ?? _firmaBilgisi;
        var tr = new CultureInfo("tr-TR");
        string T(decimal d) => d.ToString("N2", tr);
        var (baslik, dayanak, saticiEtiketi) = belge.Tur switch
        {
            EtkiAlani.Modeller.Muhasebe.GiderPusulasiTuru.MustahsilMakbuzu => ("Müstahsil Makbuzu", "VUK md. 235", "Çiftçi (satıcı)"),
            EtkiAlani.Modeller.Muhasebe.GiderPusulasiTuru.KiraOdemesi => ("Kira Ödeme Belgesi", "GVK md. 94/5-a", "Kiraya veren"),
            EtkiAlani.Modeller.Muhasebe.GiderPusulasiTuru.SerbestMeslekMakbuzu => ("Serbest Meslek Ödemesi", "GVK md. 94/2", "Serbest meslek erbabı"),
            _ => ("Gider Pusulası", "VUK md. 234", "Malı satan / işi yapan")
        };

        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html lang='tr'><head><meta charset='utf-8'><title>" + baslik + " - " + H(belge.BelgeNo) + "</title><style>" + GetCommonCss() +
            " .nusha { page-break-after: always; } .nusha:last-child { page-break-after: auto; } @media screen { .nusha + .nusha { margin-top: 32px; padding-top: 32px; border-top: 2px dashed #CBD5E1; } }" +
            " .iptal { color:#B91C1C; border:2px solid #B91C1C; display:inline-block; padding:4px 12px; font-weight:800; transform:rotate(-4deg); margin-bottom:8px; }</style></head><body>");
        sb.AppendLine("<div class='toolbar no-print'><button onclick='window.print()'>🖨️ Yazdır / PDF Kaydet</button></div>");
        foreach (var nusha in new[] { "Asıl (satıcıya verilir)", "Suret (işletmede kalır)" })
        {
            sb.AppendLine("<div class='container nusha'>");
            sb.AppendLine("<table class='header-table'><tr><td>" + FirmaKunyesiHtml(f) + "</td>");
            sb.AppendLine("<td class='doc-title-box'><div class='doc-title'>" + baslik + "</div><div style='font-weight:700;'>No: " + H(belge.BelgeNo) + "</div>" +
                "<div>Tarih: " + belge.Tarih.ToString("dd.MM.yyyy", tr) + "</div><div style='color:#64748B; font-size:12px;'>" + H(nusha) + " · " + dayanak + "</div></td></tr></table>");
            if (belge.IptalEdildi) sb.AppendLine("<div class='iptal'>İPTAL EDİLMİŞTİR</div>");

            var satici = new List<string> { "<strong>" + H(belge.SaticiAdSoyad) + "</strong>" };
            if (!string.IsNullOrWhiteSpace(belge.SaticiTcKimlikNo)) satici.Add("T.C. Kimlik No: " + H(belge.SaticiTcKimlikNo));
            if (!string.IsNullOrWhiteSpace(belge.SaticiAdres)) satici.Add(H(belge.SaticiAdres));
            sb.AppendLine("<table class='info-grid'><tr><td><div class='info-label'>" + saticiEtiketi + "</div><div class='info-value'>" +
                string.Join("<br>", satici) + "</div></td>");
            var aciklamaHtml = (string.IsNullOrWhiteSpace(belge.Aciklama) ? "-" : H(belge.Aciklama)) +
                (string.IsNullOrWhiteSpace(belge.KarsiBelgeNo) ? "" : "<br>Makbuz no: " + H(belge.KarsiBelgeNo));
            sb.AppendLine("<td><div class='info-label'>Açıklama</div><div class='info-value'>" + aciklamaHtml + "</div></td></tr></table>");

            sb.AppendLine("<table class='data-table'><thead><tr><th>Malın / işin cinsi</th><th class='text-right'>Miktar</th><th>Birim</th><th class='text-right'>Birim fiyat</th><th class='text-right'>Tutar (TL)</th></tr></thead><tbody>");
            foreach (var k in belge.Kalemler.Where(k => !k.Silindi).OrderBy(k => k.Id))
                sb.AppendLine("<tr><td>" + H(k.Cinsi) + "</td><td class='text-right'>" + k.Miktar.ToString("0.###", tr) + "</td><td>" + H(k.Birim) +
                    "</td><td class='text-right'>" + k.BirimFiyat.ToString("N2", tr) + "</td><td class='text-right'>" + T(k.Tutar) + "</td></tr>");
            sb.AppendLine("<tr style='font-weight:700;'><td colspan='4'>Brüt tutar</td><td class='text-right'>" + T(belge.BrutTutar) + "</td></tr>");
            sb.AppendLine("<tr><td colspan='4'>Gelir vergisi kesintisi (stopaj) %" + belge.StopajOrani.ToString("0.##", tr) + "</td><td class='text-right'>" + T(belge.StopajTutari) + "</td></tr>");
            if (belge.KdvTutari > 0)
                sb.AppendLine("<tr><td colspan='4'>KDV %" + belge.KdvOrani.ToString("0.##", tr) + " (eklenir)</td><td class='text-right'>" + T(belge.KdvTutari) + "</td></tr>");
            sb.AppendLine("<tr style='font-weight:700;'><td colspan='4'>Ödenen net tutar</td><td class='text-right'>" + T(belge.NetTutar) + "</td></tr>");
            sb.AppendLine("</tbody></table>");
            sb.AppendLine("<p style='font-size:12px; color:#334155;'>Yalnız: " + H(EtkiAlani.Yardimcilar.TutarYazici.Yaziyla(belge.NetTutar)) + " nakden / hesaben ödenmiştir.</p>");
            sb.AppendLine("<table class='signature-table'><tr><td><div class='signature-line'>" + H(f.FirmaUnvani) + "<br><span style='font-weight:400;'>Düzenleyen - Kaşe / İmza</span></div></td>" +
                "<td><div class='signature-line'>" + H(belge.SaticiAdSoyad) + "<br><span style='font-weight:400;'>Parayı aldım - İmza</span></div></td></tr></table>");
            sb.AppendLine("<div class='footer-note'>Kesilen gelir vergisi muhtasar beyanname ile beyan edilir.</div>");
            sb.AppendLine("</div>");
        }
        sb.AppendLine("</body></html>");
        return sb.ToString();
    }

    public async Task<string> GiderPusulasiYazdirAsync(EtkiAlani.Modeller.Muhasebe.GiderPusulasi belge)
    {
        var html = GiderPusulasiHtmlUret(belge, await FirmaBilgisiGetirAsync(belge.SirketId));
        return await DosyayaKaydetVeAcAsync(html, null, $"Belge_{belge.BelgeNo}.html");
    }

    public string SayimTutanagiHtmlUret(EtkiAlani.Modeller.Stok.StokSayimi sayim, FirmaBilgisi? firma = null)
    {
        var f = firma ?? _firmaBilgisi;
        var tr = new CultureInfo("tr-TR");
        string M(decimal d) => d.ToString("#,##0.###", tr);
        string T(decimal d) => d.ToString("N2", tr);
        var durum = sayim.Durum switch
        {
            EtkiAlani.Modeller.Stok.StokSayimDurumu.Onaylandi => "Onaylandı" + (sayim.OnayTarihi is { } o ? " (" + o.ToLocalTime().ToString("dd.MM.yyyy HH:mm", tr) + ")" : ""),
            EtkiAlani.Modeller.Stok.StokSayimDurumu.Iptal => "İPTAL",
            _ => "Devam ediyor (stoğa işlenmedi)"
        };
        var satirlar = sayim.Kalemler.Where(k => !k.Silindi)
            .OrderBy(k => k.Urun?.Ad ?? "", StringComparer.Create(tr, true)).ToList();

        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html lang='tr'><head><meta charset='utf-8'><title>Sayım Tutanağı - " + H(sayim.SayimNo) + "</title><style>" + GetCommonCss() +
            " .fazla { color:#047857; font-weight:700; } .eksik { color:#B91C1C; font-weight:700; }</style></head><body>");
        sb.AppendLine("<div class='toolbar no-print'><button onclick='window.print()'>🖨️ Yazdır / PDF Kaydet</button></div>");
        sb.AppendLine("<div class='container'>");
        sb.AppendLine("<table class='header-table'><tr><td>" + FirmaKunyesiHtml(f, false) + "</td>");
        sb.AppendLine("<td class='doc-title-box'><div class='doc-title'>Stok Sayım Tutanağı</div><div style='font-weight:700;'>No: " + H(sayim.SayimNo) + "</div>" +
            "<div>Tarih: " + sayim.Tarih.ToString("dd.MM.yyyy", tr) + "</div><div>Depo: " + H(sayim.Depo?.DepoAdi ?? "") + "</div>" +
            "<div style='color:#64748B; font-size:12px;'>Durum: " + H(durum) + "</div></td></tr></table>");
        if (!string.IsNullOrWhiteSpace(sayim.Aciklama))
            sb.AppendLine("<p style='font-size:13px;'>" + H(sayim.Aciklama) + "</p>");

        sb.AppendLine("<table class='data-table'><thead><tr><th>Kod</th><th>Ürün</th><th>Birim</th><th class='text-right'>Kayıtlı</th><th class='text-right'>Sayılan</th>" +
            "<th class='text-right'>Fark</th><th class='text-right'>Birim maliyet</th><th class='text-right'>Fark tutarı (TL)</th></tr></thead><tbody>");
        foreach (var k in satirlar)
        {
            var sinif = k.FarkMiktari > 0 ? " fazla" : k.FarkMiktari < 0 ? " eksik" : "";
            sb.AppendLine("<tr><td>" + H(k.Urun?.Kod ?? "") + "</td><td>" + H(k.Urun?.Ad ?? ("#" + k.UrunId)) + "</td><td>" + H(k.Urun?.Birim ?? "") +
                "</td><td class='text-right'>" + M(k.SistemMiktari) + "</td><td class='text-right'>" + M(k.SayilanMiktar) +
                "</td><td class='text-right" + sinif + "'>" + (k.FarkMiktari > 0 ? "+" : "") + M(k.FarkMiktari) +
                "</td><td class='text-right'>" + T(k.BirimFiyat) + "</td><td class='text-right" + sinif + "'>" + T(k.ToplamFarkTutari) + "</td></tr>");
        }
        var fazla = satirlar.Where(k => k.FarkMiktari > 0).Sum(k => k.ToplamFarkTutari);
        var eksik = -satirlar.Where(k => k.FarkMiktari < 0).Sum(k => k.ToplamFarkTutari);
        sb.AppendLine("<tr style='font-weight:700;'><td colspan='7'>Sayım fazlası (" + satirlar.Count(k => k.FarkMiktari > 0) + " ürün)</td><td class='text-right fazla'>" + T(fazla) + "</td></tr>");
        sb.AppendLine("<tr style='font-weight:700;'><td colspan='7'>Sayım eksiği (" + satirlar.Count(k => k.FarkMiktari < 0) + " ürün)</td><td class='text-right eksik'>" + T(eksik) + "</td></tr>");
        sb.AppendLine("<tr style='font-weight:700;'><td colspan='7'>Net fark (" + satirlar.Count + " ürün sayıldı)</td><td class='text-right'>" + T(fazla - eksik) + "</td></tr>");
        sb.AppendLine("</tbody></table>");
        sb.AppendLine("<p style='font-size:12px; color:#334155;'>Kayıtlı miktar, sayım onaylandığı andaki depo stoğudur; onaylanmamış sayımda kaydedildiği andaki stoktur. Fark tutarı ürünün alış fiyatıyla hesaplanır.</p>");
        sb.AppendLine("<table class='signature-table'><tr><td><div class='signature-line'>Sayımı yapan<br><span style='font-weight:400;'>Ad Soyad - İmza</span></div></td>" +
            "<td><div class='signature-line'>Kontrol eden<br><span style='font-weight:400;'>Ad Soyad - İmza</span></div></td>" +
            "<td><div class='signature-line'>" + H(f.FirmaUnvani) + "<br><span style='font-weight:400;'>Onaylayan - Kaşe / İmza</span></div></td></tr></table>");
        sb.AppendLine("</div></body></html>");
        return sb.ToString();
    }

    public async Task<string> SayimTutanagiYazdirAsync(EtkiAlani.Modeller.Stok.StokSayimi sayim)
    {
        var html = SayimTutanagiHtmlUret(sayim, await FirmaBilgisiGetirAsync(sayim.SirketId));
        return await DosyayaKaydetVeAcAsync(html, null, $"Sayim_{sayim.SayimNo}.html");
    }

    public Task BelgeyiGoruntuleVeYazdirAsync(string htmlIcerik, string geciciBelgeAdi)
    {
        // Uzantısız dosyayı Windows tarayıcıda açamaz, "hangi programla açılsın" diye sorar.
        var dosyaAdi = geciciBelgeAdi.EndsWith(".html", StringComparison.OrdinalIgnoreCase) ? geciciBelgeAdi : geciciBelgeAdi + ".html";
        var tempPath = Path.Combine(Path.GetTempPath(), string.Concat(dosyaAdi.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)));
        File.WriteAllText(tempPath, htmlIcerik, Encoding.UTF8);
        Process.Start(new ProcessStartInfo(tempPath) { UseShellExecute = true });
        return Task.CompletedTask;
    }

    private async Task<string> DosyayaKaydetVeAcAsync(string htmlIcerik, string? hedefDosyaYolu, string varsayilanDosyaAdi)
    {
        string path = hedefDosyaYolu ?? Path.Combine(Path.GetTempPath(), varsayilanDosyaAdi);
        await File.WriteAllTextAsync(path, htmlIcerik, Encoding.UTF8);

        // Kullanıcıya otomatik aç
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch { }

        return path;
    }
}
