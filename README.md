# SnowHere! ❄

Windows masaüstüne kar yağdıran, açık kaynaklı küçük bir uygulama. Kar ekranın altında ve pencerelerin üstünde birikir. Yerdeki kardan kartopu yuvarlayıp kardan adam yapabilirsin. Uygulama istersen bulunduğun yerdeki gerçek hava durumunu da ekrana yansıtır.

Sürüm: **26.1.1**

*English summary below.*

## 26.1.1'de yeni

- **Rüzgârda uçan nesneler:** sert rüzgârda yapraklar, poşetler ve kâğıtlar rüzgârın hızıyla uçar, takla atar, poşetler şişip yükselir. Rüzgâr dinince yere konarlar, yeniden esince havalanırlar.
- **Kar savrulması:** sert rüzgârda (yaklaşık 28 km/sa üstü) yerdeki ve pencere üstlerindeki kar tozu kalkar, rüzgâr yönünde taşınır, kenarlarda birikinti yapar ve pencere kenarlarından uçup düşer.
- **Dolu:** dolulu fırtınada (Auto mod) ya da elle açınca dolu yağar. Taneler zıplar, kartoplarına ve kardan adamlara çarpar, sonra erir.
- **Fareyle kar küreme:** karın üstünde sağ tıkı basılı tutup sürükle. Kar küreğin önünde yığılır, pencere kenarından itersen aşağı düşer.
- **Kızakla kayan kardan adam:** ara sıra karlı bir pencere üstünden ya da ekranın kenarından kızakla kayan küçük bir kardan adam gelir. Kartopuna çarparsa devrilir.
- **Fizik motoru:** her şey artık Rengine : Snow 0.2.0 ile çalışıyor (bkz. aşağıda).

## Özellikler

- **Detaylı kar:** üç katmanda, dönen altıgen ve dallı kristaller. Yerdeki kar yığınında doku ve pırıltılar var.
- **Pencerelerin üstünde kar:** açık pencerelerin üst kenarında kar birikir ve buz sarkıtları oluşur. Pencereyi taşıyınca ya da kapatınca kar aşağı dökülür.
- **Kartopu ve kardan adam:** yerdeki karı tutup sürükleyince kartopu büyür, bırakırken fırlatabilirsin. Üç büyük topu üst üste koyunca kardan adam olur.
- **Ragdoll fiziği:** kardan adam sallanır, sert çarpınca dağılır, şapkası, havucu ve kolları etrafa saçılır. Yüksekten düşen kartopu parçalanır.
- **Kar araçları:** ara sıra kar küreme aracı ve kar motoru geçer. Kızakla kayan kardan adamlar da gelir.
- **Rüzgâr:** yaprak, poşet ve kâğıt uçurur, karı savurur.
- **Dolu:** zıplayan ve eriyen dolu taneleri.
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
| Kar küremek | Karın üstünde sağ tıkı basılı tut ve sürükle |
| Dolu / kızakçı | ❄ simgesine sağ tıkla → **Dolu yağdır** / **Kızakçı kardan adam gönder** |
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

Uygulamanın kodu `SnowHere.cs` dosyasında. Fizik için `Rengine\` klasöründeki **Rengine : Snow** kaynakları da aynı exe'ye derlenir, o yüzden `Rengine\` klasörü `SnowHere.cs` ile aynı yerde olmalı.

## Fizik motoru: Rengine : Snow

SnowHere!'in bütün fiziği (kar yağışı, yağmur, rüzgâr, yerdeki ve pencerelerdeki kar, erime, kartopları, kardan adamlar, su gideri, buz sarkıtları) **Rengine : Snow** ile çalışır. Rengine, EFE STUDIOS'un açık kaynaklı 2D fizik motoru serisidir. Başka oyunlarda da kullanılabilir.

SnowHere! sadece çizimi, menüleri, pencere takibini, araçları ve hava durumu/konum kısmını yapar.

## Lisans

Copyright (C) 2026 EFE STUDIOS

SnowHere! [GNU General Public License v3.0](LICENSE) ile lisanslanmıştır. Kodu kullanabilir, değiştirebilir ve dağıtabilirsin. Değiştirdiğin sürümü dağıtırsan onu da aynı lisansla açık kaynak olarak paylaşman gerekir.

`Rengine\` klasöründeki Rengine ve Rengine : Snow, EFE STUDIOS tarafından [Apache License 2.0](Rengine/LICENSE) ile lisanslanmıştır (Apache-2.0, GPL-3.0 ile uyumludur). Ayrıntılar ve atıf: [Rengine/NOTICE](Rengine/NOTICE).

Built with Rengine by EFE STUDIOS.

---

## English summary

Version **26.1.1** adds wind-blown leaves, plastic bags and paper, blowing and drifting snow, hail, shovelling snow with the right mouse button, and snowmen sledding down snowy windows.

SnowHere! is a small open-source Windows app that makes it snow on your desktop. Snow piles up at the bottom of the screen and on top of windows. You can roll snowballs, build ragdoll snowmen that fall apart, and watch snowplows drive by. The optional **Auto mode** mirrors the real weather at your location (snow, rain with a drain, wind that slowly pushes windows, melting, thunder). It detects VPNs and does not trust a VPN's location. The app runs at low priority and throttles itself while you play fullscreen games.

All physics run on **Rengine : Snow**, EFE STUDIOS' open-source 2D physics engine series, which is in the `Rengine/` folder and is compiled into the same exe.

Download `SnowHere.exe` from Releases, or build it with `build.bat` (uses the C# compiler that ships with Windows; keep the `Rengine/` folder next to `SnowHere.cs`). SnowHere! is licensed under GPL-3.0. Rengine and Rengine : Snow are licensed under Apache-2.0 (see `Rengine/LICENSE` and `Rengine/NOTICE`). Built with Rengine by EFE STUDIOS.
