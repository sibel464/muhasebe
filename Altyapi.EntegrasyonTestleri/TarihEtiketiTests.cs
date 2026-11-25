using Altyapi.Veri;
using EtkiAlani.Modeller.Guvenlik;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Altyapi.EntegrasyonTestleri;

// Ekrandan gelen "yerel" ya da etiketsiz tarih kaydı düşürmez: saat değiştirilmeden UTC etiketiyle yazılır.
// (Tahsilat ekranından çekle tahsilat, varsayılan vade tarihi yerel olduğu için hiç kaydedilemiyordu.)
[Collection("PostgreSQL integration")]
public sealed class TarihEtiketiTests(IsolatedPostgreSqlFixture fixture)
{
    [Fact]
    public async Task Yerel_ve_etiketsiz_tarih_saati_degismeden_kaydedilir()
    {
        fixture.RequireDatabase();
        var yerel = new DateTime(2026, 3, 4, 10, 30, 0, DateTimeKind.Local);
        var etiketsiz = new DateTime(2026, 3, 5, 8, 15, 0, DateTimeKind.Unspecified);
        int id1, id2;
        await using (var b = new MuhasebeBaglami(fixture.Options))
        {
            await b.Database.MigrateAsync();
            var a1 = new AuditLog { TabloAdi = "Deneme", KayitId = "t1", Tarih = yerel };
            var a2 = new AuditLog { TabloAdi = "Deneme", KayitId = "t2", Tarih = etiketsiz };
            b.AuditLoglar.AddRange(a1, a2);
            await b.SaveChangesAsync();
            (id1, id2) = (a1.Id, a2.Id);
        }
        await using (var b = new MuhasebeBaglami(fixture.Options))
        {
            var t1 = (await b.AuditLoglar.AsNoTracking().SingleAsync(x => x.Id == id1)).Tarih;
            var t2 = (await b.AuditLoglar.AsNoTracking().SingleAsync(x => x.Id == id2)).Tarih;
            Assert.Equal(new DateTime(2026, 3, 4, 10, 30, 0), DateTime.SpecifyKind(t1, DateTimeKind.Unspecified));
            Assert.Equal(new DateTime(2026, 3, 5, 8, 15, 0), DateTime.SpecifyKind(t2, DateTimeKind.Unspecified));
        }
    }
}
