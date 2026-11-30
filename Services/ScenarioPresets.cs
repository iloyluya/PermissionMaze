using PermissionMaze.Engine;
using PermissionMaze.Models;

namespace PermissionMaze.Services;

/// <summary>Senaryo oluşturucuda yüklenebilen hazır senaryolar.</summary>
internal static class ScenarioPresets
{
    public const string DefaultId = "kurumsal-sunucu";

    public static IReadOnlyList<ScenarioPreset> All { get; } = new[]
    {
        new ScenarioPreset(DefaultId, "Kurumsal sunucu",
            "Geliştirme, finans ve web ekiplerinin paylaştığı, birkaç bilinçli hata içeren sunucu.", CorporateServer),
        new ScenarioPreset("web-sunucusu", "Web sunucusu",
            "www-data servis hesabı, dağıtım betikleri ve yapılandırma dosyaları.", WebServer),
        new ScenarioPreset("bos-sistem", "Boş sistem",
            "Yalnızca temel dizinler ve iki kullanıcı. Kendi senaryonuzu buradan kurun.", Minimal)
    };

    /// <summary>Tüm senaryolarda kullanılan kadro.</summary>
    public static ScenarioBuilder Staff(string name, string description) => new ScenarioBuilder(name, description)
        .Group("sudo", 27)
        .Group("dev", 2001)
        .Group("finans", 2002)
        .User("ayse", 1001, "Ayşe Yılmaz — Kıdemli geliştirici", "dev", "sudo")
        .User("mehmet", 1002, "Mehmet Demir — Geliştirici", "dev")
        .User("zeynep", 1003, "Zeynep Kaya — Finans müdürü", "finans")
        .User("emre", 1004, "Emre Çelik — Finans analisti", "finans")
        .User("stajyer", 1005, "Stajyer hesabı");

    private static ScenarioDocument CorporateServer() =>
        Staff("Kurumsal sunucu", "Geliştirme, finans ve web ekiplerinin paylaştığı sunucu. Analiz panelinde bilinçli olarak bırakılmış hataları bulun.")
            .Service("www-data", 33, "Web sunucusu servis hesabı", "/var/www")
            .Dir("/etc", "root", "root", "755")
            .File("/etc/passwd", "root", "root", "644", "root:x:0:0:root:/root:/bin/bash\nayse:x:1001:1001::/home/ayse:/bin/bash")
            .File("/etc/shadow", "root", "root", "600", "root:$6$gizli$...:19700:0:99999:7:::", sensitive: true)
            .File("/etc/app.conf", "root", "root", "666", "listen=8080\nlog_level=info")
            .Dir("/home", "root", "root", "755")
            .Dir("/home/ayse", "ayse", "ayse", "750")
            .File("/home/ayse/notlar.txt", "ayse", "ayse", "644", "Sprint planı: izin denetimi modülü.")
            .Dir("/home/ayse/.ssh", "ayse", "ayse", "700")
            .File("/home/ayse/.ssh/id_rsa", "ayse", "ayse", "600", "-----BEGIN OPENSSH PRIVATE KEY-----\n(simülasyon)\n-----END OPENSSH PRIVATE KEY-----", sensitive: true)
            .Dir("/home/mehmet", "mehmet", "mehmet", "755")
            .File("/home/mehmet/yapilacaklar.md", "mehmet", "mehmet", "666", "- Testleri yaz\n- Kod incelemesi")
            .Dir("/home/zeynep", "zeynep", "zeynep", "700")
            .File("/home/zeynep/butce-2026.xlsx", "zeynep", "zeynep", "600", "(ikili içerik)", sensitive: true)
            .Dir("/home/emre", "emre", "emre", "750")
            .Dir("/home/stajyer", "stajyer", "stajyer", "750")
            .Dir("/srv", "root", "root", "755")
            .Dir("/srv/proje", "root", "dev", "775")
            .File("/srv/proje/deploy.sh", "ayse", "dev", "777", "#!/bin/sh\nrsync -a build/ /var/www/")
            .File("/srv/proje/config.json", "ayse", "dev", "664", "{ \"env\": \"prod\" }")
            .File("/srv/proje/README.md", "ayse", "dev", "755", "# Proje")
            .Dir("/srv/finans", "zeynep", "finans", "750")
            .File("/srv/finans/maaslar.csv", "zeynep", "finans", "640", "ad,maas\nayse,95000", sensitive: true)
            .Dir("/srv/arsiv", "root", "finans", "740")
            .File("/srv/arsiv/rapor-2025.pdf", "root", "finans", "640", "(ikili içerik)")
            .Dir("/opt", "root", "root", "755")
            .Dir("/opt/gizli", "root", "root", "755")
            .File("/opt/gizli/api-keys.env", "root", "root", "644", "PAYMENT_API_KEY=sk_live_simulasyon", sensitive: true)
            .Dir("/var", "root", "root", "755")
            .Dir("/var/www", "www-data", "www-data", "755")
            .File("/var/www/index.html", "www-data", "www-data", "644", "<h1>Merhaba</h1>")
            .Dir("/var/log", "root", "root", "755")
            .File("/var/log/app.log", "root", "root", "644", "INFO başlatıldı")
            .Expect("stajyer", "/opt/gizli/api-keys.env", AccessKind.Read, false, "Stajyer API anahtarlarını okuyamamalı")
            .Expect("emre", "/srv/finans/maaslar.csv", AccessKind.Read, true, "Finans analisti maaş tablosunu okuyabilmeli")
            .Expect("mehmet", "/srv/proje", AccessKind.Create, true, "Geliştiriciler projeye dosya ekleyebilmeli")
            .Build();

    private static ScenarioDocument WebServer() =>
        Staff("Web sunucusu", "Bir web uygulamasının dağıtım düzeni. www-data yalnızca okuyabilmeli, dağıtımı geliştiriciler yapmalı.")
            .Service("www-data", 33, "Web sunucusu servis hesabı", "/var/www")
            .Dir("/var", "root", "root", "755")
            .Dir("/var/www", "root", "root", "755")
            .Dir("/var/www/html", "ayse", "dev", "777")
            .File("/var/www/html/index.php", "ayse", "dev", "666", "<?php require 'config.php'; ?>")
            .File("/var/www/html/config.php", "ayse", "dev", "644", "<?php $db_password = 'simulasyon'; ?>", sensitive: true)
            .Dir("/var/www/html/uploads", "www-data", "www-data", "777")
            .Dir("/var/log", "root", "root", "755")
            .Dir("/var/log/nginx", "www-data", "www-data", "750")
            .File("/var/log/nginx/access.log", "www-data", "www-data", "640", "GET / 200")
            .Dir("/home", "root", "root", "755")
            .Dir("/home/ayse", "ayse", "ayse", "750")
            .Dir("/home/mehmet", "mehmet", "mehmet", "750")
            .Build();

    private static ScenarioDocument Minimal() =>
        new ScenarioBuilder("Boş sistem", "Temel dizinler ve iki kullanıcı.")
            .Group("ekip", 2001)
            .User("ayse", 1001, "Ayşe Yılmaz", "ekip")
            .User("mehmet", 1002, "Mehmet Demir")
            .Dir("/home", "root", "root", "755")
            .Dir("/home/ayse", "ayse", "ayse", "750")
            .Dir("/home/mehmet", "mehmet", "mehmet", "750")
            .Dir("/srv", "root", "root", "755")
            .Build();
}
