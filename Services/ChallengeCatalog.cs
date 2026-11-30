using PermissionMaze.Engine;
using PermissionMaze.Models;
using static PermissionMaze.Engine.AccessKind;

namespace PermissionMaze.Services;

public sealed record ChallengeDefinition(
    string Id,
    int Number,
    string Title,
    string Difficulty,
    string Story,
    string Objective,
    IReadOnlyList<string> Concepts,
    IReadOnlyList<string> Hints,
    string StartUser,
    string StartCwd,
    Func<ScenarioDocument> Scenario,
    IReadOnlyList<ChallengeGoal> Goals);

/// <summary>Güvenlik görevleri. Her biri kendi başlangıç senaryosunu kurar.</summary>
internal static class ChallengeCatalog
{
    public static IReadOnlyList<ChallengeDefinition> All { get; } = new[]
    {
        new ChallengeDefinition("gizli-dosya", 1, "Gizli dosyayı koru", "Kolay",
            "İnsan kaynakları klasöründeki personel listesi herkes tarafından okunabiliyor. Stajyer hesabı dâhil herkes maaş ve TC kimlik bilgilerine ulaşabiliyor.",
            "personel.csv dosyasını finans ekibi dışındaki herkese kapatın; duyuru dosyası herkese açık kalsın.",
            new[] { "diğerleri sınıfı", "chmod", "grup üyeliği" },
            new[]
            {
                "Önce sorunu görün: 'ls -l' ile dosyanın izinlerine bakın. Son üç karakter diğerleri sınıfıdır.",
                "emre finans grubunun üyesi; dosyanın grubu da finans. Grup sınıfının r izni ona yeter.",
                "Çözüm: chmod o-r personel.csv  (sonuç 640). Dizini kapatırsanız duyuru da kapanır."
            },
            "zeynep", "/srv/ik",
            () => ScenarioPresets.Staff("Görev 1 — Gizli dosya", "İK klasöründe herkese açık personel listesi.")
                .Dir("/srv", "root", "root", "755")
                .Dir("/srv/ik", "zeynep", "finans", "755")
                .File("/srv/ik/personel.csv", "zeynep", "finans", "644", "ad,tc,maas\nayse,1234567xxxx,95000", sensitive: true)
                .File("/srv/ik/duyuru.txt", "zeynep", "finans", "644", "Yıllık izin talepleri 1 Kasım'a kadar.")
                .Dir("/home", "root", "root", "755")
                .Dir("/home/zeynep", "zeynep", "zeynep", "700")
                .Build(),
            new ChallengeGoal[]
            {
                new AccessGoal("stajyer personel.csv dosyasını okuyamamalı", "stajyer", "/srv/ik/personel.csv", Read, false),
                new AccessGoal("mehmet (geliştirici) personel.csv dosyasını okuyamamalı", "mehmet", "/srv/ik/personel.csv", Read, false),
                new AccessGoal("emre (finans) personel.csv dosyasını okuyabilmeli", "emre", "/srv/ik/personel.csv", Read, true),
                new AccessGoal("zeynep (sahip) dosyayı düzenleyebilmeli", "zeynep", "/srv/ik/personel.csv", Write, true),
                new AccessGoal("Duyuru herkes tarafından okunabilir kalmalı", "stajyer", "/srv/ik/duyuru.txt", Read, true)
            }),

        new ChallengeDefinition("salt-okuma", 2, "Yalnızca okuma yetkisi ver", "Kolay",
            "Ayşe mimari belgesini kod incelemesi için Mehmet ile paylaşmak istiyor. Mehmet belgeyi okuyabilmeli ama değiştirememeli; başka hiç kimse görmemeli.",
            "mimari.md dosyasını Mehmet'e salt okunur açın, diğer herkese kapalı tutun.",
            new[] { "chgrp", "grup sınıfı", "salt okuma" },
            new[]
            {
                "Mehmet'i kapsayan ama finans ekibini kapsamayan bir grup bulun: 'id mehmet' ve 'id ayse' çıktısını karşılaştırın.",
                "Ayşe dosyanın sahibi olduğu ve dev grubunun üyesi olduğu için 'chgrp dev mimari.md' komutunu kendisi çalıştırabilir.",
                "Ardından gruba yalnızca r verin: chmod 640 mimari.md"
            },
            "ayse", "/srv/tasarim",
            () => ScenarioPresets.Staff("Görev 2 — Salt okuma", "Ayşe'nin özel mimari belgesi.")
                .Dir("/srv", "root", "root", "755")
                .Dir("/srv/tasarim", "ayse", "ayse", "755")
                .File("/srv/tasarim/mimari.md", "ayse", "ayse", "600", "# Mimari\nKatmanlar: API, Motor, Depolama")
                .Dir("/home", "root", "root", "755")
                .Dir("/home/ayse", "ayse", "ayse", "750")
                .Build(),
            new ChallengeGoal[]
            {
                new AccessGoal("mehmet mimari.md dosyasını okuyabilmeli", "mehmet", "/srv/tasarim/mimari.md", Read, true),
                new AccessGoal("mehmet mimari.md dosyasını değiştirememeli", "mehmet", "/srv/tasarim/mimari.md", Write, false),
                new AccessGoal("ayse dosyayı okuyup yazabilmeli", "ayse", "/srv/tasarim/mimari.md", Write, true),
                new AccessGoal("emre (finans) dosyayı okuyamamalı", "emre", "/srv/tasarim/mimari.md", Read, false),
                new AccessGoal("stajyer dosyayı okuyamamalı", "stajyer", "/srv/tasarim/mimari.md", Read, false)
            }),

        new ChallengeDefinition("ortak-klasor", 3, "Ortak çalışma klasörü", "Orta",
            "Tasarım ekibi (ayse, mehmet, zeynep) için /srv/ortak açıldı ama root:root 700 bırakıldı. Ekipten kimse dosya ekleyemiyor, plan.txt de yalnızca Ayşe'ye açık.",
            "Ekibin klasörde dosya oluşturup birbirinin dosyalarını düzenleyebilmesini sağlayın; ekip dışını tamamen dışarıda bırakın.",
            new[] { "dizinde w + x", "chgrp", "sudo" },
            new[]
            {
                "Dizin root'a ait; sahibi olmadığınız bir düğümün iznini değiştirmek için 'sudo' gerekir. Ayşe sudo grubunda.",
                "Dizinde dosya oluşturmak için grup sınıfında w ve x birlikte gerekir: sudo chgrp tasarim /srv/ortak ve sudo chmod 770 /srv/ortak",
                "plan.txt de tasarim grubunda; grup için okuma-yazma verin: chmod 660 plan.txt"
            },
            "ayse", "/srv",
            () => ScenarioPresets.Staff("Görev 3 — Ortak klasör", "Tasarım ekibinin ortak klasörü yanlış yapılandırılmış.")
                .Group("tasarim", 2004)
                .Dir("/srv", "root", "root", "755")
                .Dir("/srv/ortak", "root", "root", "700")
                .File("/srv/ortak/plan.txt", "ayse", "tasarim", "600", "Q4 tasarım planı")
                .Build()
                .WithMembers("tasarim", "ayse", "mehmet", "zeynep"),
            new ChallengeGoal[]
            {
                new AccessGoal("ayse /srv/ortak içinde dosya oluşturabilmeli", "ayse", "/srv/ortak", Create, true),
                new AccessGoal("mehmet /srv/ortak içinde dosya oluşturabilmeli", "mehmet", "/srv/ortak", Create, true),
                new AccessGoal("zeynep /srv/ortak içinde dosya oluşturabilmeli", "zeynep", "/srv/ortak", Create, true),
                new AccessGoal("mehmet plan.txt dosyasını okuyabilmeli", "mehmet", "/srv/ortak/plan.txt", Read, true),
                new AccessGoal("zeynep plan.txt dosyasını düzenleyebilmeli", "zeynep", "/srv/ortak/plan.txt", Write, true),
                new AccessGoal("emre (ekip dışı) klasörde dosya oluşturamamalı", "emre", "/srv/ortak", Create, false),
                new AccessGoal("stajyer klasörü listeleyememeli", "stajyer", "/srv/ortak", Read, false),
                new AccessGoal("stajyer plan.txt dosyasını okuyamamalı", "stajyer", "/srv/ortak/plan.txt", Read, false)
            }),

        new ChallengeDefinition("gereksiz-yazma", 4, "Gereksiz yazma izinlerini kaldır", "Orta",
            "Web kökünde her şey 777 ve 666. Herhangi bir hesap sayfayı ya da dağıtım betiğini değiştirebilir; bu, sunucuyu ele geçirmenin en kısa yoludur.",
            "Herkese açık yazma izinlerini kaldırın; web servisi ve geliştirici ekibi işini yapmaya devam etsin.",
            new[] { "o+w riski", "çalıştırılabilir betikler", "servis hesapları" },
            new[]
            {
                "Güvenlik Analizi panelinde 'Herkes tarafından yazılabilir' bulgularını listeleyin.",
                "Diğerleri sınıfından w kaldırmak için: chmod o-w dosya. Dizinler için de geçerli.",
                "uploads dizini www-data'ya ait; onu değiştirmek için sudo gerekir: sudo chmod 770 uploads"
            },
            "ayse", "/var/www/html",
            () => ScenarioPresets.Staff("Görev 4 — Gereksiz yazma", "Her şeyi 777 olan web kökü.")
                .Service("www-data", 33, "Web sunucusu servis hesabı", "/var/www")
                .Dir("/var", "root", "root", "755")
                .Dir("/var/www", "root", "root", "755")
                .Dir("/var/www/html", "ayse", "dev", "777")
                .File("/var/www/html/index.html", "ayse", "dev", "666", "<h1>Kurumsal site</h1>")
                .File("/var/www/html/config.php", "ayse", "dev", "666", "<?php $cache = true; ?>")
                .File("/var/www/html/deploy.sh", "ayse", "dev", "777", "#!/bin/sh\ngit pull && systemctl reload nginx")
                .Dir("/var/www/html/uploads", "www-data", "www-data", "777")
                .Build(),
            new ChallengeGoal[]
            {
                new NoFindingsGoal("/var/www altında herkes tarafından yazılabilir düğüm kalmamalı", "/var/www", Severity.Info, "world-writable-file", "world-writable-dir"),
                new AccessGoal("stajyer deploy.sh betiğini değiştirememeli", "stajyer", "/var/www/html/deploy.sh", Write, false),
                new AccessGoal("stajyer uploads içine dosya bırakamamalı", "stajyer", "/var/www/html/uploads", Create, false),
                new AccessGoal("www-data index.html dosyasını değiştirememeli", "www-data", "/var/www/html/index.html", Write, false),
                new AccessGoal("www-data index.html dosyasını okuyabilmeli", "www-data", "/var/www/html/index.html", Read, true),
                new AccessGoal("www-data config.php dosyasını okuyabilmeli", "www-data", "/var/www/html/config.php", Read, true),
                new AccessGoal("www-data uploads içine dosya yazabilmeli", "www-data", "/var/www/html/uploads", Create, true),
                new AccessGoal("mehmet (dev) index.html dosyasını güncelleyebilmeli", "mehmet", "/var/www/html/index.html", Write, true),
                new AccessGoal("ayse deploy.sh betiğini çalıştırabilmeli", "ayse", "/var/www/html/deploy.sh", Execute, true)
            }),

        new ChallengeDefinition("dizin-gecis", 5, "Dizin geçişi problemi", "Orta",
            "Analistler q3.txt dosyasını okuyamıyor. Dosyanın kendisi analist grubuna r veriyor, ama 'Erişim engellendi' hatası alıyorlar. Sorun dosyada değil, yolda.",
            "Analistlerin raporlara ulaşmasını sağlayın; ekip dışındakiler raporları göremesin.",
            new[] { "dizinde x (arama)", "namei -l", "r ile x farkı" },
            new[]
            {
                "emre olarak 'namei -l /data/raporlar/2026/q3.txt' çalıştırın: hangi bileşende durduğuna bakın.",
                "/data/raporlar grup için r-- veriyor: adlar listelenir ama içeri girilemez. Geçiş için x gerekir.",
                "Dizin root'a ait. 'su' ile root olun ve: chmod 750 /data/raporlar  (dönmek için 'exit')."
            },
            "emre", "/data",
            () => ScenarioPresets.Staff("Görev 5 — Dizin geçişi", "Grup r izni var ama x yok.")
                .Group("analist", 2005)
                .Dir("/data", "root", "root", "755")
                .Dir("/data/raporlar", "root", "analist", "740")
                .Dir("/data/raporlar/2026", "root", "analist", "750")
                .File("/data/raporlar/2026/q3.txt", "root", "analist", "640", "Q3 gelir: 4,2 milyon")
                .Build()
                .WithMembers("analist", "emre", "zeynep"),
            new ChallengeGoal[]
            {
                new AccessGoal("emre q3.txt dosyasını okuyabilmeli", "emre", "/data/raporlar/2026/q3.txt", Read, true),
                new AccessGoal("zeynep q3.txt dosyasını okuyabilmeli", "zeynep", "/data/raporlar/2026/q3.txt", Read, true),
                new AccessGoal("emre /data/raporlar dizinine girebilmeli", "emre", "/data/raporlar", Execute, true),
                new AccessGoal("stajyer q3.txt dosyasını okuyamamalı", "stajyer", "/data/raporlar/2026/q3.txt", Read, false),
                new AccessGoal("stajyer /data/raporlar dizinini listeleyememeli", "stajyer", "/data/raporlar", Read, false),
                new AccessGoal("analistler rapora yazamamalı", "emre", "/data/raporlar/2026/q3.txt", Write, false)
            }),

        new ChallengeDefinition("en-az-ayricalik", 6, "En az ayrıcalık ilkesi", "Zor",
            "Uygulama sunucusu aceleyle kurulmuş: /opt/app altında her şey 777, gizli anahtarlar 644. Her hesap ancak işi için gereken kadar yetkiye sahip olmalı.",
            "Servis hesabı çalışmaya devam etsin, ops ekibi günlükleri okuyabilsin, başka hiç kimse hiçbir şeye dokunamasın.",
            new[] { "en az ayrıcalık", "servis hesabı", "chown", "derinlemesine savunma" },
            new[]
            {
                "Her dosya için 'bunu kim, ne için kullanıyor?' sorusunu sorun. app.env yalnızca 'uygulama' hesabının okuyacağı bir dosya.",
                "Grubu servis hesabı yapın ki sahibi root kalsın: chown root:uygulama app.env run.sh; chmod 640 app.env; chmod 750 run.sh",
                "Günlükler: chown -R uygulama:ops logs; chmod 750 logs; chmod 640 logs/app.log; son olarak chmod 755 /opt/app"
            },
            "root", "/opt/app",
            () => ScenarioPresets.Staff("Görev 6 — En az ayrıcalık", "Her şeyi açık bırakılmış uygulama dizini.")
                .Service("uygulama", 900, "Uygulama servis hesabı", "/opt/app")
                .Group("ops", 2006)
                .Dir("/opt", "root", "root", "755")
                .Dir("/opt/app", "root", "root", "777")
                .File("/opt/app/app.env", "root", "root", "644", "DB_PASSWORD=simulasyon\nJWT_SECRET=simulasyon", sensitive: true)
                .File("/opt/app/run.sh", "root", "root", "777", "#!/bin/sh\nexec ./server --config app.env")
                .Dir("/opt/app/logs", "root", "root", "777")
                .File("/opt/app/logs/app.log", "root", "root", "666", "INFO sunucu başlatıldı")
                .Build()
                .WithMembers("ops", "mehmet"),
            new ChallengeGoal[]
            {
                new AccessGoal("uygulama app.env dosyasını okuyabilmeli", "uygulama", "/opt/app/app.env", Read, true),
                new AccessGoal("stajyer app.env dosyasını okuyamamalı", "stajyer", "/opt/app/app.env", Read, false),
                new AccessGoal("mehmet (ops) app.env dosyasını okuyamamalı", "mehmet", "/opt/app/app.env", Read, false),
                new AccessGoal("uygulama run.sh betiğini çalıştırabilmeli", "uygulama", "/opt/app/run.sh", Execute, true),
                new AccessGoal("uygulama run.sh betiğini değiştirememeli", "uygulama", "/opt/app/run.sh", Write, false),
                new AccessGoal("uygulama logs içine yeni günlük yazabilmeli", "uygulama", "/opt/app/logs", Create, true),
                new AccessGoal("uygulama app.log dosyasına yazabilmeli", "uygulama", "/opt/app/logs/app.log", Write, true),
                new AccessGoal("mehmet (ops) app.log dosyasını okuyabilmeli", "mehmet", "/opt/app/logs/app.log", Read, true),
                new AccessGoal("mehmet (ops) app.log dosyasını değiştirememeli", "mehmet", "/opt/app/logs/app.log", Write, false),
                new AccessGoal("stajyer günlükleri okuyamamalı", "stajyer", "/opt/app/logs/app.log", Read, false),
                new AccessGoal("stajyer /opt/app içine dosya bırakamamalı", "stajyer", "/opt/app", Create, false),
                new NoFindingsGoal("/opt/app altında orta veya daha ciddi bulgu kalmamalı", "/opt/app", Severity.Medium)
            }),

        new ChallengeDefinition("silme-korumasi", 7, "Silmeye karşı koruma", "Zor",
            "Arşivdeki sözleşme 644: kimse içeriğini değiştiremez. Yine de Mehmet dosyayı sildi. Linux'ta silme hakkı dosyanın değil, bulunduğu dizinin iznidir.",
            "Ekip arşivi okuyabilsin ama Ayşe dışında kimse arşivden dosya silemesin.",
            new[] { "silme semantiği", "dizinde w", "sahiplik" },
            new[]
            {
                "Haritada mehmet için sozlesme.pdf üzerinde 'Silme' sınaması yapın: karar /srv/arsiv dizininde veriliyor.",
                "Dizindeki w biti, içindeki tüm dosyaların silinmesine izin verir. Grup sınıfından w'yi kaldırırsanız Ayşe'nin de yazma hakkı gider; dizin ona ait olmalı.",
                "Çözüm: sudo chown ayse /srv/arsiv; sudo chmod 750 /srv/arsiv"
            },
            "ayse", "/srv/arsiv",
            () => ScenarioPresets.Staff("Görev 7 — Silme koruması", "Herkesin yazabildiği arşiv dizini.")
                .Dir("/srv", "root", "root", "755")
                .Dir("/srv/arsiv", "root", "dev", "777")
                .File("/srv/arsiv/sozlesme.pdf", "ayse", "dev", "644", "(imzalı sözleşme)")
                .File("/srv/arsiv/teklif.pdf", "ayse", "dev", "644", "(teklif)")
                .Build(),
            new ChallengeGoal[]
            {
                new AccessGoal("mehmet sozlesme.pdf dosyasını okuyabilmeli", "mehmet", "/srv/arsiv/sozlesme.pdf", Read, true),
                new AccessGoal("mehmet sozlesme.pdf dosyasını silememeli", "mehmet", "/srv/arsiv/sozlesme.pdf", Delete, false),
                new AccessGoal("stajyer sozlesme.pdf dosyasını silememeli", "stajyer", "/srv/arsiv/sozlesme.pdf", Delete, false),
                new AccessGoal("ayse arşive yeni dosya ekleyebilmeli", "ayse", "/srv/arsiv", Create, true),
                new AccessGoal("ayse eski dosyaları silebilmeli", "ayse", "/srv/arsiv/teklif.pdf", Delete, true),
                new AccessGoal("stajyer arşivi listeleyememeli", "stajyer", "/srv/arsiv", Read, false)
            })
    };

    private static ScenarioDocument WithMembers(this ScenarioDocument doc, string group, params string[] members)
    {
        doc.Groups.First(g => g.Name == group).Members.AddRange(members);
        return doc;
    }
}
