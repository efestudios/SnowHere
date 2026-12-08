# Rengine

**Rengine**, EFE STUDIOS'un açık kaynaklı 2D fizik motoru serisidir. Serinin merkezinde **Rengine çekirdeği** var. Çekirdek gövdeleri, eklemleri, yüzeyleri, parçacıkları ve modül sistemini içerir. Serideki her motor çekirdeğe bir **modül** olarak takılır.

| Paket | Ne yapar |
|---|---|
| **Rengine** (çekirdek) | Gövdeler, eklemler (kırılabilir), yüzeyler, kuvvet alanları (rüzgâr, sürüklenme), parçacıklar, sabit zaman adımı, olaylar, modül sistemi |
| **Rengine : Snow** | Hava durumu fiziği: kar ve yağmur yağışı, rüzgâr, kar örtüsü, erime, pervaz/pencere üstünde kar, kartopu, kardan adam (ragdoll), su ve gider, buz sarkıtları |

*English below.*

## Özellikler

**Çekirdek (Rengine)**
- Pozisyon tabanlı dinamik. Yığınlar ve eklemler kararlı kalır, üst üste binen gövdeler patlamaz.
- Daire gövdeler: dinamik, kinematik, statik. Sürtünme, sekme ve yuvarlanma desteklenir.
- Eklemler: `DistanceJoint` (ip modu var), `OffsetJoint` (yığın, kardan adam), `PinJoint`. Her eklem bir eşikte kırılabilir.
- Yüzeyler:
  - `HeightField`: zemin ve yığılan malzeme. Doğal eğim açısıyla kayar. `AddArea(x, alan, yarıçap)` malzemeyi yumuşak bir tümsek olarak ekler.
  - `PlatformSurface`: tek yönlü, hareket edebilen platform.
  - Tek yönlü yüzeyler (`IOneWaySurface`) alttan gelen ya da zaten içinde olan gövdeyi yukarı fırlatmaz, geçirir.
  - `SegmentSurface`: rampa ve duvar.
- Kuvvet alanları: rüzgâr (ani esintilerle), sürüklenme, çekim noktası, bölgesel kuvvet.
- Parçacık sistemi: on binlerce hafif parçacık, yüzeylere konar.
- Sabit zaman adımı. `Update(dt)` her bilgisayarda aynı sonucu verir. Aynı tohum aynı simülasyonu üretir.
- Olaylar: çarpma (`Impact`), eklem kırılması, gövde ekleme/çıkarma, adım öncesi/sonrası.
- Modül sistemi: `IRengineModule` ile kendi motorunu çekirdeğe tak.
- `WindBlownSystem`: rüzgârın taşıdığı hafif nesneler (yaprak, poşet, kâğıt). Takla atar, çırpınır, rüzgâr dinince yere konar.

**Rengine : Snow**
- `WeatherSystem`: hava durumu. WMO kodlarını (Open-Meteo vb.) doğrudan okur ve hava değişimlerini yumuşak geçişle yapar. Rüzgâr yönünü ekrana çevirir, fırtınada şimşek üretir.
- `Snowpack`:
  - Zeminde ve pervazlarda kar birikir.
  - Kar dik yamaçtan kayar, kenardan düşer.
  - Sıcakta erir ve suya dönüşür.
  - Pervaz hareket edince üstündeki kar dökülür.
- `Precipitation`: kar taneleri (salınarak düşer), yağmur damlaları ve düşen kar parçaları.
- `SnowballSystem`: kartopu kar üstünde yuvarlandıkça büyür ve iz bırakır. Sert çarpınca parçalanır.
- `SnowmanBuilder`: üst üste konan 3 büyük top kardan adam olur. Kardan adam sallanır, sert darbeyle dağılır, şapkası ve burnu uçar.
- `WaterFlow`: su çukurlara dolar, düzleşir ve gidere akar.
- `IcicleSystem`: buz sarkıtları 0°C civarında büyür, sıcakta erir.
- `SnowDrift`: sert rüzgâr kar tozunu kaldırır, rüzgâr yönünde taşır, duvar dibinde ve kuytuda birikinti yapar.
- Dolu (`WeatherState.Hail`, `PrecipitationKind.Hail`): taneler zıplar, gövdelere çarpar (`HailHit`), sonra erir.
- Kürek: `Snowpack.Shovel` karı bir bıçak gibi önüne iter, açık kenardan aşağı döker.
- `SnowScene`: hepsini tek satırda kurar.

## Hızlı başlangıç

```csharp
using Rengine;
using Rengine.Snow;

// 1920x1080 ekran, Y aşağı doğru (ekran koordinatı)
var scene = SnowScene.Create(new RRect(0, 0, 1920, 1080));

// Gerçek hava durumu: WMO kodu 73 (kar), -2°C, 15 km/sa batıdan rüzgâr
scene.Weather.Set(WmoWeather.FromCode(73, -2f, 15f, 270f));

// Pencere üstü gibi kar tutan bir pervaz
var ledge = scene.AddLedge(400, 300, 600);

// Bir kartopu
var ball = scene.Snowballs.Create(new Vec2(200, 900), 20);

// Her karede:
scene.World.Update(deltaSeconds);

// Çizim için veriler:
//   scene.Ground.Columns              -> kar yüksekliği (sütun sütun)
//   scene.Precipitation[i]            -> kar taneleri / damlalar
//   scene.Snowballs.Balls             -> kartopları (Position, Radius, Body.Rotation)
//   scene.Water.Depths                -> su derinliği
//   scene.Icicles.Icicles             -> buz sarkıtları
```

Sadece çekirdek:

```csharp
var world = new World(new Vec2(0, 980));
world.AddSurface(new HeightField(0, 600, 200, 4));     // zemin
var a = world.CreateBody(new Vec2(100, 100), 20);
var b = world.CreateBody(new Vec2(100, 60), 15);
var joint = world.AddConstraint(new OffsetJoint(a, b));
joint.BreakThreshold = 12;                              // 12 birimden fazla esnerse kırılır
world.Impact += hit => Console.WriteLine("Çarpma: " + hit.Speed);
world.Update(1f / 60f);
```

Kendi modülün:

```csharp
class MyEngine : RengineModule
{
    public override string Name => "Rengine : Benim Motorum";
    public override void PostStep(World world, float dt) { /* her adımda */ }
}
world.AddModule(new MyEngine());
```

## Derleme

[.NET SDK](https://dotnet.microsoft.com/download) gerekir. Sonra:

```bat
build.bat
```

Betik kütüphaneleri derler ve testleri çalıştırır. Çıktılar `netstandard2.0` DLL'leridir. Bu DLL'ler .NET Framework 4.6.1+, .NET 5–10, Unity, MonoGame ve Godot (C#) ile çalışır.

Kod C# 5 ile yazıldı. İstersen `.cs` dosyalarını doğrudan kendi projene ekleyebilirsin. Windows ile gelen `csc.exe` bile derler. **SnowHere!** böyle yapıyor: `SnowHere.cs` ile `Rengine\src\Rengine\*.cs` ve `Rengine\src\Rengine.Snow\*.cs` dosyalarını tek bir exe'ye derliyor.

## Lisans: Apache-2.0 (atıf zorunlu)

Copyright 2026 EFE STUDIOS

Rengine [Apache License 2.0](LICENSE) ile lisanslanmıştır.

- ✅ Ücretsiz kullanabilir, değiştirebilir, **kapalı kaynak** ve **ticari** ürünlerde kullanabilirsin. Kendi kodunu açman gerekmez.
- ❗ **Atıf zorunludur.** Rengine'i (değiştirilmiş ya da değiştirilmemiş haliyle) içeren her dağıtımda [LICENSE](LICENSE) ve [NOTICE](NOTICE) dosyalarını korumalısın. NOTICE'taki "EFE STUDIOS" atfı kaldırılamaz.
- ❗ Değiştirdiğin dosyalara değiştirdiğini belirten bir not eklemelisin.

Hazır atıf satırı (jenerik, "hakkında" ekranı vb. için): `RengineInfo.Credit` → *"Built with Rengine by EFE STUDIOS"*

---

## English

**Rengine** is an open-source 2D physics engine series by EFE STUDIOS. The **Rengine core** is the base of the series: bodies, breakable joints, surfaces (height fields, one-way and moving platforms, segments), force fields (gusty wind, drag, radial), particles, a fixed time step with events, and a module system. Every engine in the series plugs into the core as a module.

**Rengine : Snow** is the weather physics engine:
- weather from WMO codes with smooth blending, wind and lightning
- a snowpack on the ground and on ledges that slides, spills, melts and dumps when a ledge moves
- snowflakes, raindrops and snow chunks
- snowballs that grow as they roll and burst on hard hits
- ragdoll snowmen built automatically from three stacked balls
- water that pools and runs into a drain
- icicles

Build with `build.bat` (needs the .NET SDK). The output is `netstandard2.0` DLLs that work with .NET Framework 4.6.1+, .NET 5–10, Unity, MonoGame and Godot C#.

**License: Apache-2.0.** Copyright 2026 EFE STUDIOS. You may use Rengine for free in closed-source and commercial products without opening your own code. Every distribution that includes Rengine **must keep the [LICENSE](LICENSE) and [NOTICE](NOTICE) files**, which credit EFE STUDIOS, and changed files must say they were changed. A ready-made credit line is `RengineInfo.Credit`.
