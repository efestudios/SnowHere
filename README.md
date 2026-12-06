# SnowHere! ❄

Windows masaüstüne kar yağdıran, açık kaynaklı küçük bir uygulama. Kar ekranın altında ve pencerelerin üstünde birikir. Yerdeki kardan kartopu yuvarlayıp kardan adam yapabilirsin. Uygulama istersen bulunduğun yerdeki gerçek hava durumunu da ekrana yansıtır.

*English summary below.*

## Özellikler

- **Detaylı kar:** üç katmanda, dönen altıgen ve dallı kristaller. Yerdeki kar yığınında doku ve pırıltılar var.
- **Pencerelerin üstünde kar:** açık pencerelerin üst kenarında kar birikir ve buz sarkıtları oluşur. Pencereyi taşıyınca ya da kapatınca kar aşağı dökülür.
- **Kartopu ve kardan adam:** yerdeki karı tutup sürükleyince kartopu büyür, bırakırken fırlatabilirsin. Üç büyük topu üst üste koyunca kardan adam olur.
- **Ragdoll fiziği:** kardan adam sallanır, sert çarpınca dağılır, şapkası, havucu ve kolları etrafa saçılır. Yüksekten düşen kartopu parçalanır.
- **Kar araçları:** ara sıra kar küreme aracı ve kar motoru geçer.
- **Auto mod (gerçek hava durumu):** bulunduğun yerdeki kar, yağmur, rüzgâr, sıcaklık ve fırtınayı ekrana yansıtır. Sıcaklık 0°C'nin üstündeyse kar erir. Rüzgâr pencereleri yavaşça iter, yağmur suyu rastgele bir yerdeki su giderine akar.
- **VPN algılama:** VPN açıksa VPN'in gösterdiği konuma güvenmez, gerçek konumu VPN'den etkilenmeyen yollarla bulmaya çalışır.
- **Oyun dostu:** düşük öncelikle çalışır. Tam ekran bir oyun açıkken kendini kısar ve kar ekranın en altına düşer.
- **Ayarlar penceresi:** her şey elle ayarlanabilir.

## Kurulum

1. [Releases](../../releases) sayfasından `SnowHere.exe` dosyasını indir.
2. Çift tıkla. Kurulum gerekmez, Windows 10 ve 11'de hazır gelen .NET Framework 4 yeterli.

Kapatmak için saatin yanındaki ❄ simgesine sağ tıkla ve **Çıkış**'ı seç.

## Kullanım

| İşlem | Nasıl |
|---|---|
| Kartopu yapmak | Yerdeki (ya da pencere üstündeki) karı sol tıkla tut ve sürükle |
| Fırlatmak | Topu sürüklerken hızlıca bırak |
| Kardan adam | Üç büyük topu üst üste bırak |
| Topu dağıtmak | Topa sağ tıkla |
| Ayarlar | ❄ simgesine sağ tıkla → **Ayarlar...** |
| Gerçek hava durumu | ❄ simgesine sağ tıkla → **Auto mod** |

Ayarları doğrudan açmak için: `SnowHere.exe --ayarlar`

## Gizlilik

Auto mod **kapalıyken** SnowHere! internete hiç bağlanmaz.

Auto mod **açıkken** konumu ve hava durumunu bulmak için şu ücretsiz servislere bağlanır:

| Servis | Ne için | Ne gönderilir |
|---|---|---|
| [Open-Meteo](https://open-meteo.com/) | Hava durumu, şehir arama | Yaklaşık koordinat ya da yazdığın şehir adı |
| [ipwho.is](https://ipwho.is/) (yedek: ip-api.com) | IP'den yaklaşık konum ve VPN kontrolü | IP adresin (her internet isteğinde olduğu gibi) |
| [BigDataCloud](https://www.bigdatacloud.com/) | Koordinattan şehir adı | Yaklaşık koordinat |

Konum önce Windows konum servisinden alınır. Bu servis kapalıysa IP adresinden tahmin edilir. VPN algılanırsa VPN tüneli atlatılmaz; konum bilgisayarın saat diliminden tahmin edilir ya da elle seçtiğin şehir kullanılır.

Ayarlar `%APPDATA%\SnowHere\ayarlar.txt` dosyasında saklanır.

## Kaynaktan derleme

Ek bir araç gerekmez. Windows ile gelen C# derleyicisi yeterli:

```bat
build.bat
```

Tüm kod tek bir dosyada: `SnowHere.cs`.

## Lisans

Copyright (C) 2026 EFE STUDIOS

SnowHere! [GNU General Public License v3.0](LICENSE) ile lisanslanmıştır. Kodu kullanabilir, değiştirebilir ve dağıtabilirsin. Değiştirdiğin sürümü dağıtırsan onu da aynı lisansla açık kaynak olarak paylaşman gerekir.

---

## English summary

SnowHere! is a small open-source Windows app that makes it snow on your desktop. Snow piles up at the bottom of the screen and on top of windows. You can roll snowballs, build ragdoll snowmen that fall apart, and watch snowplows drive by. The optional **Auto mode** mirrors the real weather at your location (snow, rain with a drain, wind that slowly pushes windows, melting, thunder). It detects VPNs and does not trust a VPN's location. The app runs at low priority and throttles itself while you play fullscreen games.

Download `SnowHere.exe` from Releases, or build it with `build.bat` (uses the C# compiler that ships with Windows). Licensed under GPL-3.0.
