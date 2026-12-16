# LabReserve — Laboratory Booking

## 🎬 Demo video

[![LabReserve demo video](docs/demo-preview.jpg)](https://github.com/SardorSanjarovich006/Laboratory_Booking/releases/download/demo-video/LabReserve-demo.mp4)

▶️ **[Demo videoni ko‘rish (4:43, MP4)](https://github.com/SardorSanjarovich006/Laboratory_Booking/releases/download/demo-video/LabReserve-demo.mp4)** · [Release sahifasi](https://github.com/SardorSanjarovich006/Laboratory_Booking/releases/tag/demo-video) · 🌐 Jonli sayt: https://labreserve.runasp.net

Videoda: Google orqali kirish, talaba bandlovi, kafedra mudiri tasdiqlashi, foydalanuvchilar va rollar, **ABAC** — sertifikat muddati tugatilganda talaba ruxsati va faol bandlovlari avtomatik bekor qilinishi, bloklash, sessiyalar va TOTP 2FA (yoqish/o‘chirish).

---

Laboratoriya jihozlarini band qilish uchun ASP.NET Core 10 ilovasi. Talaba faqat xavfsizlik instruktajidan o‘tgan va faol sertifikatga ega bo‘lsa jihoz band qila oladi. Ilova RBAC/ABAC, SQLite, server sessiyalari, TOTP 2FA, Google OAuth 2.0 + PKCE va audit jurnalidan foydalanadi.

## Tezkor boshlash

Talablar: .NET 10 SDK.

```powershell
cd LaboratoryBooking
Copy-Item .env.example .env
# Avval .env ichidagi majburiy App__DataProtectionKey qiymatini yarating
# HTTPS ishga tushirish uchun App__PublicBaseUrl=https://localhost:7200 qilib belgilang
dotnet dev-certs https --trust
dotnet run --launch-profile https
```

Ilova: `https://localhost:7200` (`http://localhost:5090` ham mavjud).
AES-GCM uchun kalit yaratish buyrug‘i va konfiguratsiya tafsilotlari [ilova README’sida](LaboratoryBooking/README.md#sozlamalar) keltirilgan.

Seed hisoblari: `student`, `lab`, `head`. Parollarni birinchi ishga tushishdan oldin `.env`da `SEED__StudentPassword`, `SEED__LabAssistantPassword`, `SEED__DepartmentHeadPassword` orqali belgilang. Qiymatlar berilmasa tasodifiy parollar yaratiladi va faqat birinchi ishga tushishda konsolga chiqariladi. Repozitoriyda demo parollar yo‘q. Mavjud hisobning paroli keyinchalik seed konfiguratsiyasi bilan o‘zgartirilmaydi.

## Muhit sozlamalari

`LaboratoryBooking/.env.example`ni `.env`ga ko‘chirib, kerakli qiymatlarni kiriting. `.env` repoga qo‘shilmasligi kerak.

| Kalit | Maqsadi |
|---|---|
| `GoogleOAuth__ClientId`, `GoogleOAuth__ClientSecret` | Google OAuth Web application credentials |
| `App__PublicBaseUrl` | Ilovaning ommaviy HTTPS manzili; OAuth callback va email havolalari uchun |
| `Smtp__Host`, `Smtp__Port`, `Smtp__Username`, `Smtp__Password`, `Smtp__From`, `Smtp__EnableSsl` | Parol tiklash va email tasdiqlash xatlari |
| `SEED__StudentPassword`, `SEED__LabAssistantPassword`, `SEED__DepartmentHeadPassword` | Birinchi seed’dagi loginlar uchun ixtiyoriy parollar |
| `Brevo__ApiKey` | Ixtiyoriy. Berilsa xatlar SMTP o‘rniga Brevo HTTP API (443-port) orqali yuboriladi — tashqi SMTP bloklangan xostinglar uchun. Jo‘natuvchi: `Smtp__From` |
| `App__DataProtectionKey` | AES-GCM TOTP secret himoyasi uchun Base64 formatidagi 32 bayt kalit |
| `Database__Path` | Ixtiyoriy SQLite yo‘li; standart `LaboratoryBooking/laboratory-booking.db` |

`App__DataProtectionKey`ni PowerShell’da yaratish:

```powershell
$rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
$bytes = New-Object byte[] 32
$rng.GetBytes($bytes)
[Convert]::ToBase64String($bytes)
$rng.Dispose()
```

Kalitni faqat `.env`ga yozing va saqlangan TOTP secretlari uchun o‘zgartirmang. Google OAuth uchun Google Cloud Console’da Web application yarating, redirect URI’ni `{App__PublicBaseUrl}/api/auth/google/callback` qilib qo‘shing, so‘ng client ID/secret’ni `.env`ga kiriting. SMTP’da `Host` va `From` majburiy; odatiy TLS port `587`, autentifikatsiya qiymatlari pochta provayderingizga bog‘liq. SMTP sozlanmagan bo‘lsa parol tiklash so‘rovi `503` qaytaradi, email tasdiqlash xatlari yuborilmaydi.

## Ruxsatlar matritsasi

| Rol | Resurs | Amal | Cheklov |
|---|---|---|---|
| Talaba | Jihozlar | Ko‘rish | Barcha jihozlar |
| Talaba | Sertifikat | Ko‘rish | Faqat o‘ziniki |
| Talaba | Bandlov | Yaratish | ABAC shartlari majburiy |
| Talaba | Bandlov | Ko‘rish, bekor qilish | Faqat o‘ziniki |
| Laborant | Jihozlar | Ko‘rish | Barcha jihozlar |
| Laborant | Sertifikat | Ko‘rish, yangilash, tugatish | Barcha talabalar |
| Laborant | Bandlov | Ko‘rish, jihozni berish, yakunlash | Barcha bandlovlar |
| Kafedra mudiri | Jihozlar | Ko‘rish | Barcha jihozlar |
| Kafedra mudiri | Foydalanuvchi | Ko‘rish, rol/blok/sessiya boshqaruvi | O‘zini va oxirgi faol mudirni bloklay olmaydi |
| Kafedra mudiri | Sertifikat | Ko‘rish, yangilash, tugatish | Barcha talabalar |
| Kafedra mudiri | Bandlov | Ko‘rish, tasdiqlash, rad etish, bekor qilish | Barcha bandlovlar |
| Kafedra mudiri | Audit | Ko‘rish | Barcha audit yozuvlari |

Obyekt darajasidagi ruxsatlar RBAC’dan tashqari tekshiriladi. Himoyalangan endpointlarda `X-User-Id` autentifikatsiya uchun qabul qilinmaydi.

### ABAC: xavfsizlik instruktaji

`ruxsat = (rol="Talaba") VA (sertifikat.instruktaj=true) VA (sertifikat.faol=true) VA (sertifikat.muddat > hozir)`

Qoida bandlov yaratish, tasdiqlash va jihozni berishdan oldin tekshiriladi. Sertifikat tugasa, ruxsat darhol bekor qilinadi, faol `Pending`/`Approved` bandlovlar bekor qilinadi va audit yozuvi yaratiladi. Sertifikatning yangi muddati ko‘pi bilan 12 oyga beriladi.

## Hujjatlar va testlar

- To‘liq sozlash, endpointlar va xavfsizlik tafsilotlari: [LaboratoryBooking/README.md](LaboratoryBooking/README.md)
- Login, Google OAuth + PKCE, 2FA, parol tiklash va ER diagrammalari: [docs/architecture.md](docs/architecture.md)
- Hisobotning oldin/keyin bo‘limi: [docs/fixes-before-after.md](docs/fixes-before-after.md)
- T1–T12 xavfsizlik regressiya testlari va curl dalillari: [docs/security-tests.md](docs/security-tests.md)

Testlarni ishga tushirish:

```powershell
dotnet test .\tests\LaboratoryBooking.Tests\LaboratoryBooking.Tests.csproj
```
