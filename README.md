# InPlay – ASP.NET Core MVC

Işık University öğrencileri için spor aktivitesi ve kampüs tesis rezervasyonu web uygulaması.
SDD'ye uygun olarak **C# + ASP.NET Core MVC (Razor View) + Bootstrap 5** ile yazıldı; veri katmanı
**Entity Framework Core + PostgreSQL** (tablo/kolon adları snake_case: `users.user_id` …).

## Çalıştırma

1. [.NET 8 SDK](https://dotnet.microsoft.com/download) ve [PostgreSQL](https://www.postgresql.org/download/) (14+) kurulu olmalı.
2. PostgreSQL'de boş bir veritabanı oluştur:
   ```bash
   psql -U postgres -c "CREATE DATABASE inplay;"
   ```
3. appsettings.example.json dosyasını kopyalayarak appsettings.json adıyla kaydet. `appsettings.json` → `ConnectionStrings:InPlayDb` içindeki kullanıcı adı / şifreyi kendi PostgreSQL bilgilerinle değiştir.
   (Şifreyi dosyaya yazmak istemezsen: `dotnet user-secrets set "ConnectionStrings:InPlayDb" "Host=localhost;Database=inplay;Username=postgres;Password=..."`)
4. Proje klasöründe:
   ```bash
   dotnet restore
   dotnet run
   ```
   İlk çalıştırmada **tüm tablolar otomatik oluşturulur** (`EnsureCreated`); içine sadece admin hesabı, spor türleri ve kulüpler eklenir (aşağıya bak).
5. Tarayıcıda `https://localhost:7180` adresini aç.

### Başlangıç verisi (veritabanı boş başlar)

İlk çalıştırmada veritabanına **sadece** sistemin çalışması için gerekenler eklenir:

| Ne | Neden |
|---|---|
| Yönetici hesabı: appsettings.json → InPlay:Admin bölümünde tanımlanan hesap | Kayıt ekranı sadece öğrenci hesabı açar; tesis ve antrenmanları admin ekler. Bilgiler `appsettings.json → InPlay:Admin` içinden değiştirilebilir. Hazır öğrenci hesabı yoktur; öğrenciler okul mailiyle kayıt olur. |
| 17 spor türü | Kayıt, etkinlik ve tesis formlarındaki seçim listeleri |
| 6 başlangıç kulübü | Antrenman programı ve kulüp temsilciliği başvurusu. Sadece `clubs` tablosu boşken eklenir; sonrasında admin **Clubs & Teams** sayfasından yönetir |

Öğrenci, tesis, etkinlik, rezervasyon vb. **hiçbir örnek veri yoktur**; hepsi uygulama üzerinden girilir.
Önerilen deneme sırası: admin ile giriş → tesis ekle → (isteğe bağlı) antrenman ekle → çıkış →
öğrenci olarak kayıt ol (okul mailine gelen 6 haneli kodu gir) → etkinlik oluştur / tesis takviminden rezervasyonlu etkinlik oluştur →
ikinci bir öğrenciyle katıl → ...

Sunum için hazır örnek verilerle doldurmak istersen boş bir veritabanında `appsettings.json → InPlay:SeedDemoData` = `true` yap
(demo öğrenci hesapları SeedData.cs dosyasında tanımlanmıştır).

### E-posta doğrulama (6 haneli kod)
Kayıt olunca hesap **doğrulanmamış** açılır ve `@isik.edu.tr` adresine 6 haneli bir kod gönderilir. Öğrenci kodu
"Check your inbox" ekranına girince hesap doğrulanır ve otomatik giriş yapılır.
- Kod 15 dakika geçerli, en fazla 5 yanlış deneme; yeni kod en erken 1 dakika sonra istenebilir.
- Kodun kendisi saklanmaz, `users.verification_code_hash` kolonunda şifre gibi hash'lenmiş hâli tutulur.

**Gerçek e-posta gönderimi (SMTP):** `appsettings.json → Smtp` doluysa MailKit ile gerçek e-posta gider. Şifre dosyaya
yazılmaz, user-secrets ile verilir (örnek Gmail + Uygulama Şifresi):
```bash
dotnet user-secrets set "Smtp:Host" "smtp.gmail.com"
dotnet user-secrets set "Smtp:User" "inplay.hesabi@gmail.com"
dotnet user-secrets set "Smtp:Password" "16haneliuygulamasifresi"
```
`Smtp` boşsa (geliştirme) e-posta gönderilmez; kod konsola yazılır ve "Check your inbox" sayfasında sarı kutuda gösterilir.
Şifre sıfırlama da aynı gönderici ile çalışır (link 30 dakika geçerli).

### Şifre sıfırlama linki (tek kullanımlık)
Link, şifrenin o anki hash'inin kısa bir parmak izini taşır (`AuthService.CreateResetToken / ReadResetToken`).
Şifre değişince parmak izi tutmaz → aynı link ikinci kez kullanılamaz. Bir e-posta adresiyle
sadece bir kez kayıt olunabilir. Kodu girilmemiş hesaplar da link isteyebilir; şifre bu linkle yenilenince e-posta da doğrulanmış olur.

### Şifre değişince oturumlar
Giriş çerezi de aynı parmak izini taşır ve her istekte kontrol edilir (`Program.cs`). Şifre değiştirilince veya sıfırlanınca
diğer cihazlardaki oturumlar kapanır; şifrenin profil sayfasından değiştirildiği cihazda oturum açık kalır.

### Rezervasyon hatırlatma bildirimi
`Services/ReservationReminderService.cs` uygulama çalışırken arka planda her 5 dakikada bir çalışır:
24 saat içinde başlayacak onaylı rezervasyonlar için öğrenciye bir kez "Reminder: ..." bildirimi gönderir
(`facility_reservations.reminder_sent_at`). Başlamasına 3 saatten az kala yapılan rezervasyonlara hatırlatma gitmez.
Etkinlik saati değişirse hatırlatma yeniden gönderilir.

### Off-campus adres önerileri (Photon API) + Google Maps linki
Create/Edit Activity'de Location kutusuna en az 3 harf yazınca (300 ms bekleyip) tarayıcı
`https://photon.komoot.io/api/?q=...` adresine istek atar; Photon, OpenStreetMap verisinden adres önerileri döndürür
(ücretsiz, API anahtarı yok, makul kullanım şartı). Seçilen yerin koordinatı `sport_activities.latitude/longitude`
kolonlarına yazılır; elle yazılan adreste koordinat boş kalır. Sayfada harita yok. Detay sayfasında
"Open in Google Maps" linki koordinatı (yoksa adresi) Google Maps'te açar – bu sadece bir link, ücretsiz.
Kod: `wwwroot/js/site.js` ("address suggestions"), `Views/Activities/Form.cshtml`, `Details.cshtml`,
`ActivityService.ApplyForm`. Not: Photon koordinatı `[boylam, enlem]` sırasıyla verir.

### Form uyarıları
`wwwroot/js/site.js` tarayıcının "Bu alanı doldurun" balonlarını kapatır; boş/yanlış alanın altında uygulamanın
kendi kırmızı mesajı çıkar ("This field is required.", "Enter a valid email address." ...). Özel mesaj için
alana `data-msg="..."` yazmak yeterli.

## Figma ekranı → sayfa

| Figma | Adres | Controller / View |
|---|---|---|
| 01 Login / 01b Error | `/Account/Login` | AccountController / Login |
| 01c / 01d / 01e Şifremi unuttum | `/Account/ForgotPassword` → `ForgotPasswordSent` → `ResetPassword?token=` | AccountController |
| 02 Register / 02b Email Verification | `/Account/Register` → `/Account/VerifyEmailSent` | AccountController |
| 03 Home (+ kullanıcı menüsü, bildirim paneli) | `/` | HomeController / Index, Shared/_Layout |
| 04 Explore (+ spor filtresi) | `/Activities` | ActivitiesController / Index |
| 05 Activity Detail | `/Activities/Details/{id}` | ActivitiesController / Details |
| 06 Create / 06b Validation / 06c Edit | `/Activities/Create`, `/Activities/Edit/{id}` | ActivitiesController / Form |
| 07 My Activities (Organizing/Joined/Waiting/Completed) | `/MyActivities?tab=...` | MyActivitiesController |
| 11 Rate Participants (modal) | `/MyActivities?tab=completed&rate={id}` veya Profil'den | Shared/_RateModal |
| 08 Facilities / 08d Fitness (paylaşımlı kapasite) / 08e Toast | `/Facilities` | FacilitiesController / Index |
| 09 Leaderboard | `/Leaderboard` | LeaderboardController |
| 10 Profile / 10b Edit / 10c Club Rep başvurusu | `/Profile`, `/Profile/Edit`, `/Profile/ClubRep` | ProfileController |
| 12 Admin Facilities / 12b Delete | `/Admin/Facilities` | AdminController |
| 13 Training Schedules | `/Admin/TrainingSchedules` | AdminController |
| 14 Rep. Requests | `/Admin/RepRequests` | AdminController |
| Clubs & Teams (ekle / düzenle / pasif yap / sil) | `/Admin/Clubs`, `/Admin/AddClub`, `/Admin/EditClub/{id}` | AdminController / FacilityTrainingService |
| 15 Attendance (no-show) | `/Admin/Attendance` | AdminController / AttendanceService |
| 16 Admin Reservations (calendar) | `/Admin/Reservations` | AdminController / ReservationService |
| 07e Take attendance (organizatör) | `/MyActivities/Attendance/{id}` | MyActivitiesController / AttendanceService |

Onay pencereleri (`data-confirm`), başarı/hata bildirimleri (TempData toast) ve boş durum ekranları tüm
sayfalarda ortak.

## Mimari (SDD bölüm 3–4 ile eşleşme)

```
Views/ (User Interface Subsystem – Razor + Bootstrap, responsive)
Controllers/ (MVC controller'lar – istekleri karşılar, yetki kontrolü)
Services/ (Application Subsystem)
   AuthService, UserService ........ Authentication & User Management
   ActivityService ................. Activity Management
   ParticipationService ............ Participation & Waiting List (+ PolicyService: no-show kuralı)
   ReservationService .............. Facility Reservation (çakışma kontrolü, haftalık takvim)
   FacilityTrainingService ......... Club Training & Facility Management (admin)
   ClubRepService .................. Club Representative Authorization
   RatingXpService ................. Rating & XP, Leaderboard
   RecommendationService ........... Kural tabanlı aktivite önerisi
   NotificationService ............. Bildirimler   ActivityLogService ... kritik işlem kaydı
Data/ (Data Access Subsystem – AppDbContext (EF Core + PostgreSQL) + SeedData)
Database/schema.sql (PostgreSQL şeması)
Models/Entities (SDD 3.4'teki 15 tablo)
```

Uygulanan iş kuralları (hepsi sunucu tarafında):
- Sadece `@isik.edu.tr` ile kayıt, e-posta doğrulama, şifreler `PasswordHasher` ile hash'li, çerez tabanlı oturum.
- Roller: `Student`, `Admin`; kulüp temsilciliği ayrı rol değil, onaylı yetki kaydı (SDD 3.5).
- Kapasite kontrolü; doluysa bekleme listesi; biri ayrılınca sıradaki **otomatik** eklenir ve bildirim alır.
- Aynı saatte tek kayıt: kabul edildiği/organize ettiği etkinlik veya kişisel tesis rezervasyonu olan öğrenci, o saatle çakışan etkinliğe katılamaz, etkinlik oluşturamaz, rezervasyon yapamaz. Kabul edilince çakışan diğer istekleri ve bekleme listesi kayıtları otomatik kapanır.
- Aynı aktiviteye tekrar istek / bekleme listesine tekrar girme engeli.
- Rezervasyonda çakışma: mevcut rezervasyonlar + kulüp antrenmanları; paylaşımlı tesiste (fitness) slot başına kapasite, kişi başı 1 rezervasyon.
- Antrenman programı kaydederken mevcut rezervasyon/antrenman çakışması engellenir.
- Tesis açık günleri: admin tesisin hangi günler açık olduğunu seçer. Kapalı günde rezervasyon, etkinlik ve antrenman kaydı engellenir; takvimde o günler taralı görünür.
- Bakım: tesis "Maintenance" yapılınca henüz başlamamış rezervasyonlar ve o tesisteki etkinlikler iptal edilir, ilgili öğrencilere bildirim gider. Tesis silinince de aynısı olur; ayrıca antrenmanları, geçmiş rezervasyonları ve bunlara bağlı no-show kısıtlamaları silinir.
- Kulüpler: admin kulüp/takım ekler (Men / Women / Mixed). Pasif kulüp yeni antrenman, temsilcilik başvurusu ve "kulüp adına etkinlik" listelerinde görünmez; geçmişi korunur. Hiç kullanılmamış kulüp silinebilir, kullanılmış olan sadece pasif yapılabilir.
- No-show: Admin, başlamış bir rezervasyonu "No-show" işaretlerse rezervasyonu yapan kişi ve (aktivite rezervasyonuysa) organizatör + tüm kabul edilmiş katılımcılar 14 gün boyunca rezervasyon yapamaz, aktivite oluşturamaz/katılamaz; o aktivitenin tamamlama XP'si geri alınır. Yanlış işaretleme "Undo" ile geri alınır (`appsettings.json → NoShowRestrictionDays`).
- Puanlama sadece tamamlanan aktivitedeki katılımcılar arasında, 1–5 arası, kişi başı bir kez.
- XP: tamamlama +20, organize +30, herkesi puanlama +10, 5★ alma +5, haftanın ilk aktivitesi +15.
- Tüm POST formlarında CSRF koruması (antiforgery), kritik işlemler `ActivityLogs` tablosuna yazılır.

## Veritabanı

- **DbContext:** `Data/AppDbContext.cs` – 15 tablo (SDD 3.4), birincil/yabancı anahtarlar, tekil indeksler ve CHECK kısıtları
  (ör. puan 1–5, kapasite > 0, bitiş > başlangıç, aynı aktiviteye tek aktif istek, aynı kulübe tek aktif temsilcilik başvurusu).
- **SQL betiği:** `Database/schema.sql` – EF'in oluşturduğu şemanın aynısı; pgAdmin'de elle kurmak veya rapora koymak için.
- **Enum'lar** metin olarak saklanır (`Open`, `Accepted`, `NoShow` …); `day_of_week` .NET numarasıdır (0 = Pazar).
- **Eşzamanlılık:** kontrol + yazma işlemleri (kapasite, bekleme listesi, çifte rezervasyon) `AppDbContext.Sync` kilidiyle
  sıralanır, veritabanındaki tekil indeksler de ikinci bir güvence sağlar (SDD 3.6).
- **Migration kullanmak istersen** (şemayı sürümlemek için):
  ```bash
  dotnet tool install --global dotnet-ef
  dotnet ef migrations add InitialCreate
  ```
  sonra `appsettings.json → InPlay:UseMigrations` = `true` yap; uygulama açılışta `Database.Migrate()` çalıştırır.
  (Migration'a geçmeden önce `EnsureCreated` ile oluşturulmuş veritabanını silmelisin.)

SDD tablolarına ek olarak tasarımın ihtiyaç duyduğu kolonlar (veritabanında karşılığı olmalı):
- `SportActivity`: `IsOffCampus`, `FacilityId`, `CustomSportName` (spor türü "Other" seçilince öğrencinin yazdığı spor adı, örn. Frisbee)
- `SportsFacility`: `SportTypeId`, `OpenTime`, `CloseTime`, `SlotMinutes`, `IsShared`, `Capacity`, `OpenDays` (açık günler; tek sayı, bit n = haftanın n. günü, 0 = Pazar; 127 = her gün, 62 = Pzt–Cum)
- `Club`: `SportTypeId`, `Category` (Mixed / Men / Women), `IsActive` – aynı isim her kategoride bir kez kullanılabilir
- `ClubRepresentativeAuthorization`: `ClubRole`, `Note`
- `Notification`: `Link`
- `ParticipationRequest`: `Attended` (organizatörün yoklaması, null = işaretlenmedi)
- `FacilityReservation`: `ActivityId` (aktivite için otomatik yapılan rezervasyon)

## Running the unit tests

The `InPlay.Tests` folder contains 42 xUnit tests for the main business rules (registration and e-mail
verification, activity validation, join requests and the waiting list, the 2-hour rule, facility
reservations, XP and recommendations). They use an in-memory database, so PostgreSQL is not needed.

```bash
cd InPlay
dotnet test InPlay.Tests
```

In Rider or Visual Studio, open `InPlay.sln` and run the tests from the Unit Tests / Test Explorer window.
