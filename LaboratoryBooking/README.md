# Laboratoriya jihozlarini band qilish

Variant 21 uchun ASP.NET Core 10 Web API va statik frontend. Tizim rollar (Talaba, Laborant, Kafedra mudiri) asosida ruxsat beradi va talabaning xavfsizlik instruktaji/sertifikatini ABAC orqali har bir tegishli amal oldidan tekshiradi.

## Ishga tushirish

Talablar: .NET 10 SDK. `.env.example`dan mahalliy `.env` nusxa oling, `Sozlamalar` bo‘limidagi ko‘rsatma bilan majburiy `App__DataProtectionKey` yarating va `.env`ga qo‘shing. HTTPS profilida:

```powershell
Copy-Item .env.example .env
# Sozlamalar bo‘limidagi usul bilan App__DataProtectionKey yarating va .envga kiriting
dotnet dev-certs https --trust
dotnet run --launch-profile https
```

Ilova `https://localhost:7200` va `http://localhost:5090` manzillarida xizmat qiladi; OpenAPI sxemasi Development muhitida `/openapi/v1.json`da mavjud. HTTPS developer sertifikati avval ishonchli qilingan bo‘lsa `dotnet dev-certs` qadamini tashlab ketish mumkin.

Boshlang‘ich login nomlari: `student`, `lab`, `head`. Parollarni birinchi ishga tushishdan oldin `.env`dagi `SEED__StudentPassword`, `SEED__LabAssistantPassword`, `SEED__DepartmentHeadPassword` orqali belgilang. Belgilanmagan parollar tasodifiy yaratiladi va faqat birinchi seed vaqtida konsolga bir marta chiqariladi. Repozitoriyda yoki README’da demo parollar yo‘q. Ma’lumotlar bazasi seed qilingandan keyin `.env`ni o‘zgartirish mavjud foydalanuvchilar parolini almashtirmaydi. Yangi ro‘yxatdan o‘tgan hisoblar faqat Talaba rolini oladi.

## Sozlamalar

Ilova `LaboratoryBooking/.env`, environment variables va `appsettings.json`dan konfiguratsiya oladi. `.env` repoga kiritilmaydi; faqat bo‘sh qiymatli `.env.example` kuzatiladi. Ichma-ich sozlamalarda `__` ishlatiladi.

| Kalit | Izoh |
|---|---|
| `Database__Path` | SQLite fayli. Standart: `laboratory-booking.db` (`LaboratoryBooking` papkasida). |
| `App__PublicBaseUrl` | OAuth callback va email havolalari uchun tashqi asosiy URL. |
| `App__DataProtectionKey` | TOTP secretlarini AES-GCM bilan shifrlash uchun Base64 formatidagi aynan 32 bayt kalit; qayta ishga tushishlar orasida o‘zgarmas bo‘lsin. |
| `SEED__StudentPassword` | Birinchi seed’dagi `student` hisobining paroli. |
| `SEED__LabAssistantPassword` | Birinchi seed’dagi `lab` hisobining paroli. |
| `SEED__DepartmentHeadPassword` | Birinchi seed’dagi `head` hisobining paroli. |
| `GoogleOAuth__ClientId`, `GoogleOAuth__ClientSecret` | Google OAuth client ma’lumotlari. |
| `Smtp__Host`, `Smtp__Port`, `Smtp__Username`, `Smtp__Password`, `Smtp__From`, `Smtp__EnableSsl` | Parolni tiklash va email tasdiqlash uchun SMTP. |

`App__DataProtectionKey` yaratish (PowerShell):

```powershell
$rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
$bytes = New-Object byte[] 32
$rng.GetBytes($bytes)
[Convert]::ToBase64String($bytes)
$rng.Dispose()
```

Chiqqan qiymatni faqat `.env`ga yozing. Kalit yo‘qolsa yoki o‘zgarsa mavjud TOTP secretlarini ochib bo‘lmaydi. Kalitni repoga, loglarga yoki issue’ga joylamang.

### Google OAuth 2.0

Google Cloud Console’da Web application OAuth client yarating. Authorized redirect URI aniq `{App__PublicBaseUrl}/api/auth/google/callback` bilan mos bo‘lsin, masalan `https://localhost:7200/api/auth/google/callback`. Quyidagilarni `.env`ga kiriting:

```text
App__PublicBaseUrl=https://localhost:7200
GoogleOAuth__ClientId=
GoogleOAuth__ClientSecret=
```

Oqim Authorization Code + PKCE (S256), 10 daqiqalik cookie-bound `state`, `nonce`, Google JWKS/RS256 imzo, issuer, audience, muddat va `email_verified` tekshiruvlaridan iborat. Faqat verified Google email va avval tasdiqlangan lokal email o‘zaro ulanadi. Client secret’ni repoga kiritmang.

### SMTP

`Smtp__Host` va `Smtp__From` majburiy; odatiy TLS port `587`, `Smtp__EnableSsl=true`. `Username`/`Password`ni SMTP provayderingiz talabiga qarab belgilang. Ishlaydigan parol tiklash va email tasdiqlash havolalari uchun SMTP hamda foydalanuvchilar kira oladigan `App__PublicBaseUrl` sozlanishi lozim. SMTP sozlanmagan bo‘lsa reset so‘rovi `503` qaytaradi; email tasdiqlash xati yuborilmaydi.

## Saqlash va ruxsat siyosati

SQLite’da `Users`, `Roles`, `Permissions`, `RolePermissions`, `Sessions`, `Certificates`, `Equipment`, `Bookings`, `AuditEvents`, `PasswordResetTokens` va `EmailVerificationTokens` jadvallari bor. Bo‘sh baza jihozlar, boshlang‘ich sertifikat va amaldagi rol-ruxsatlar matritsasi bilan seed qilinadi. Sessiya va bir martalik tokenlarning xom qiymatlari saqlanmaydi; bazada SHA-256 hash bo‘ladi. OAuth pending state va brute-force hisoblagichi xotirada saqlanadi.

Parol BCrypt work factor 12 bilan saqlanadi. Parol kamida 10 belgi bo‘lishi, username/email qismini o‘z ichiga olmasligi va `Resources/common-passwords.txt` ro‘yxatida bo‘lmasligi kerak. Ro‘yxat ilova ishga tushganda bir marta xotiraga yuklanadi; faylda 127 524 ta parol bor: SecLists’ning to‘liq 10 000 talik ro‘yxati va 1 000 000 talik ro‘yxatdagi 10 va undan uzun belgili barcha parollar (manba va litsenziya faylning boshida ko‘rsatilgan). Solishtirish katta-kichik harfga bog‘liq emas.

### Rol × resurs × amal

RBAC ruxsatlari SQLite’dagi `Roles`, `Permissions`, `RolePermissions` jadvallaridan olinadi. Quyidagi har bir amal serverda tekshiriladi; scope/obyekt qoidalari RBAC’dan tashqari bajariladi.

| Rol | Resurs | Amal | Obyekt/scope sharti |
|---|---|---|---|
| Talaba | Jihozlar | Ko‘rish | Barcha jihozlar |
| Talaba | Sertifikat | Ko‘rish | Faqat o‘z sertifikati |
| Talaba | Bandlov | Yaratish | ABAC sharti bajarilishi shart |
| Talaba | Bandlov | Ko‘rish, bekor qilish | Faqat o‘z bandlovlari |
| Laborant | Jihozlar | Ko‘rish | Barcha jihozlar |
| Laborant | Sertifikat | Ko‘rish, yangilash, tugatish | Barcha talabalar |
| Laborant | Bandlov | Ko‘rish, jihozni berish, yakunlash | Barcha bandlovlar |
| Kafedra mudiri | Jihozlar | Ko‘rish | Barcha jihozlar |
| Kafedra mudiri | Foydalanuvchi | Ko‘rish, rolni o‘zgartirish | O‘z rolini o‘zgartira olmaydi; oxirgi faol mudir himoyalangan |
| Kafedra mudiri | Foydalanuvchi/sessiya | Bloklash, blokdan chiqarish, ko‘rish/bekor qilish | O‘zini bloklay olmaydi; bloklanganda sessiyalar bekor qilinadi |
| Kafedra mudiri | Sertifikat | Ko‘rish, yangilash, tugatish | Barcha talabalar |
| Kafedra mudiri | Bandlov | Ko‘rish, tasdiqlash, rad etish, bekor qilish | Barcha bandlovlar |
| Kafedra mudiri | Audit | Ko‘rish | Barcha audit yozuvlari |

### Formal ABAC qoida

`ruxsat = (rol="Talaba") VA (sertifikat.instruktaj=true) VA (sertifikat.faol=true) VA (sertifikat.muddat > hozir)`

Qoidaga moslik bandlov yaratish, mudir tasdiqlashi va laborant jihozni berishidan oldin serverda tekshiriladi. Sertifikat tugashi aniqlansa u nofaol qilinadi, faol `Pending`/`Approved` bandlovlar bekor qilinadi va audit yozuvi yaratiladi (lazy tekshiruv hamda 5 daqiqalik background worker). Renewal muddati hozirdan keyin va ko‘pi bilan 12 oy bo‘lishi kerak.

## Autentifikatsiya va himoya

- Himoyalangan endpointlarda `LabReserve.Session` HttpOnly, Secure, SameSite=Lax cookie tekshiriladi; `X-User-Id` autentifikatsiya manbai emas. Fallback authorization siyosati autentifikatsiyani talab qiladi.
- Xom 32 baytli sessiya tokeni cookie’da, SHA-256 hash’i SQLite’da saqlanadi. Sessiya 8 soatdan keyin yoki 30 daqiqa inactivity’dan so‘ng tugaydi; login tokenni almashtiradi.
- 5 ta noto‘g‘ri login urinishidan keyin IP + normallashtirilgan login 15 daqiqaga bloklanadi.
- TOTP secret AES-GCM bilan shifrlanadi. Qayta ishlatilgan yoki eski TOTP time-step rad etiladi; zaxira kodlari hash ko‘rinishida va bir martalik. QR ilova ichida yaratiladi. Yoqilgan 2FA’ni qayta sozlash va o‘chirish uchun joriy TOTP talab etiladi; parol tiklash 2FA’ni o‘chirmaydi.
- Reset token SHA-256 hash ko‘rinishida, bir martalik va 15 daqiqalik; resetdan so‘ng barcha sessiyalar bekor qilinadi.
- `POST`, `PUT`, `PATCH`, `DELETE` so‘rovlari `X-Requested-With: XMLHttpRequest` talab qiladi. CSP, X-Content-Type-Options, Referrer-Policy, frame cheklovi va Production HSTS qo‘llanadi.
- Bloklash, blokdan chiqarish, sessiyalarni ko‘rish/bekor qilish, auth rad etishlar va sertifikat hodisalari audit qilinadi.

## Muhim endpointlar

| Usul | Yo‘l | Ruxsat |
|---|---|---|
| `POST` | `/api/auth/register`, `/api/auth/login` | Anonim; login maydoniga login yoki email kiritiladi (`@` bo‘lsa email). Google orqali yaratilgan hisob parolni tiklagach email bilan kira oladi |
| `GET` | `/api/auth/google`, `/api/auth/google/callback` | Anonim |
| `POST` | `/api/auth/password/reset-request`, `/api/auth/password/reset-confirm`, `/api/auth/email/verify` | Anonim |
| `POST` | `/api/auth/2fa/setup`, `/api/auth/2fa/verify`, `/api/auth/2fa/disable` | Sessiyali foydalanuvchi |
| `PUT` | `/api/auth/me` | Sessiyali foydalanuvchi; faqat `fullName` qabul qilinadi, `role` va boshqa maydonlar e’tiborsiz qoldiriladi |
| `GET` | `/api/equipment`, `/api/bookings`, `/api/certificates` | Tegishli role policy; talaba faqat o‘z yozuvlarini ko‘radi |
| `POST` | `/api/bookings?equipmentId={id}` | Talaba; ABAC sharti bilan |
| `PATCH` | `/api/bookings/{id}/approve`, `/reject` | Kafedra mudiri |
| `PATCH` | `/api/bookings/{id}/check-out`, `/complete` | Laborant |
| `PATCH` | `/api/bookings/{id}/cancel` | Talaba (o‘ziniki) yoki kafedra mudiri |
| `POST` | `/api/students/{id}/certificate/renew`, `/expire` | Laborant yoki kafedra mudiri |
| `POST` | `/api/users/{id}/block`, `/unblock` | Kafedra mudiri |
| `GET` / `DELETE` | `/api/users/{id}/sessions`, `/api/users/{id}/sessions/{sessionId}` | Kafedra mudiri |

## Testlar va qo‘shimcha hujjatlar

```powershell
dotnet test .\tests\LaboratoryBooking.Tests\LaboratoryBooking.Tests.csproj
```

- T1–T12 kutilyotgan/haqiqiy natijalar va curl misollari: [../docs/security-tests.md](../docs/security-tests.md)
- Login, Google OAuth + PKCE, 2FA, password reset va ER diagrammalari: [../docs/architecture.md](../docs/architecture.md)
- Hisobot uchun oldin/keyin tahlili: [../docs/fixes-before-after.md](../docs/fixes-before-after.md)
