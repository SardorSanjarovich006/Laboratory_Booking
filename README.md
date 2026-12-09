🔬 LabReserve — Laboratory Booking

Laboratoriya jihozlarini xavfsiz band qilish tizimi Rollarga asoslangan (RBAC) va atributlarga asoslangan (ABAC) ruxsatlar, 2FA, Google OAuth 2.0 va audit jurnali bilan.

Показать изображение Показать изображение Показать изображение Показать изображение

📑 Mundarija
Loyiha haqida
Imkoniyatlar
Texnologiyalar
Tezkor boshlash
Sozlamalar
Demo hisoblar
Rollar va ruxsatlar
Bandlov hayot sikli
API
Xavfsizlik
Loyiha tuzilmasi
Ma'lumotlarni saqlash va cheklovlar
Rejalar
📖 Loyiha haqida

LabReserve — talabalar laboratoriya jihozlarini (osiloskop, spektrometr, 3D printer va h.k.) onlayn band qilishi, laborant va kafedra mudiri esa jarayonni nazorat qilishi uchun yaratilgan ASP.NET Core Web API loyihasi. Frontend (vanilla HTML/CSS/JS) shu server ichidan wwwroot orqali xizmat qiladi — alohida build yoki Node.js kerak emas.

Loyihaning asosiy g‘oyasi: jihozni faqat xavfsizlik instruktajidan o‘tgan, sertifikati amal qilayotgan talaba band qila oladi. Bu qoida har safar serverda tekshiriladi.

✨ Imkoniyatlar
Yo‘nalish	Tafsilot
🧪 Jihozlar va bandlov	Jihozlar ro‘yxati, vaqt oralig‘i bo‘yicha bandlov, vaqt to‘qnashuvini (409) aniqlash
🔄 Tasdiqlash jarayoni	Pending → Approved → CheckedOut → Completed, rad etish va bekor qilish
🎓 ABAC: xavfsizlik sertifikati	Instruktaj, faol holat va amal qilish muddati bandlov hamda jihoz berishdan oldin tekshiriladi
⏱️ Avtomatik bekor qilish	Fon xizmati har 5 daqiqada muddati tugagan sertifikatlarni o‘chiradi
👥 RBAC	Talaba, Laborant, Kafedra mudiri rollari va obyekt darajasidagi tekshiruvlar
🔐 Autentifikatsiya	Login/parol (BCrypt), server sessiyasi, Google OAuth 2.0 + PKCE
📲 2FA (TOTP)	Authenticator ilovasi + 10 ta bir martalik zaxira kod
🛡️ Himoya	Brute-force bloklash, parol siyosati, parolni tiklash, email tasdiqlash
📜 Audit jurnali	Kirish, rad etilgan ruxsat va rol o‘zgarishlari SQLite’da saqlanadi
🧰 Texnologiyalar
Backend: C# / ASP.NET Core Web API (net10.0), Controllers
Ma’lumotlar bazasi: SQLite (Microsoft.Data.Sqlite)
Xavfsizlik: BCrypt.Net-Next, Otp.NET (TOTP), Microsoft.IdentityModel.Protocols.OpenIdConnect (Google JWKS)
API hujjati: OpenAPI (Microsoft.AspNetCore.OpenApi)
Frontend: vanilla HTML, CSS, JavaScript (wwwroot/)
🚀 Tezkor boshlash
Talablar
.NET 10 SDK
(ixtiyoriy) Google OAuth va SMTP sozlamalari — Sozlamalar bo‘limiga qarang
Ishga tushirish
bash
git clone https://github.com/SardorSanjarovich006/Laboratory_Booking.git
cd Laboratory_Booking/LaboratoryBooking

# (ixtiyoriy) muhit o‘zgaruvchilari faylini yarating
cp .env.example .env

dotnet run --launch-profile http

Ilova ochiladi: http://localhost:5090 — login ekrani paydo bo‘ladi va demo hisoblar bilan kirish mumkin.

Manzil	Vazifasi
http://localhost:5090	Veb-interfeys
https://localhost:7200	HTTPS profili (--launch-profile https)
/openapi/v1.json	OpenAPI sxemasi (faqat Development muhitida)

💡 Windows PowerShell’da cp o‘rniga Copy-Item .env.example .env ishlating.

⚙️ Sozlamalar

Sozlamalar appsettings.json, muhit o‘zgaruvchilari yoki LaboratoryBooking/.env faylidan o‘qiladi (.env .gitignoreda). Ichma-ich kalitlar uchun __ ishlatiladi.

ini
# Google OAuth 2.0 (ixtiyoriy)
GoogleOAuth__ClientId=
GoogleOAuth__ClientSecret=

# SMTP — parolni tiklash va email tasdiqlash uchun
Smtp__Host=
Smtp__Port=587
Smtp__Username=
Smtp__Password=
Smtp__From=
Smtp__EnableSsl=true

# Ilovaning tashqi manzili (email havolalari va OAuth callback uchun)
App__PublicBaseUrl=http://localhost:5090
O‘zgaruvchi	Standart	Izoh
Database__Path	data/laboratory-booking.db	SQLite fayli yo‘li (avtomatik yaratiladi)
App__PublicBaseUrl	http://localhost:5090	Havolalar va callback asosi
GoogleOAuth__*	—	Bo‘sh bo‘lsa, Google orqali kirish ishlamaydi
Smtp__*	—	Bo‘sh bo‘lsa, parol tiklash va email tasdiqlash xatlari yuborilmaydi
Google OAuth 2.0 ulash
Google Cloud Consoleda Web application turidagi OAuth client yarating.
Authorized redirect URI sifatida qo‘shing: http://localhost:5090/api/auth/google/callback (productionda: https://your-host/api/auth/google/callback)
GoogleOAuth__ClientId va GoogleOAuth__ClientSecret qiymatlarini .envga yozing.

Oqim: Authorization Code + PKCE (S256), bir martalik state va nonce, Google JWKS orqali RS256 imzo, issuer / audience / muddat / email_verified tekshiruvlari. Faqat tasdiqlangan Google email mavjud (va tasdiqlangan) hisobga ulanadi.

👤 Demo hisoblar

⚠️ Faqat lokal sinov uchun. Productionda bu hisoblarni o‘chiring yoki parollarini almashtiring.

Rol	Login	Parol
🎓 Talaba	student	Sardor!Lab2026
🧑‍🔬 Laborant	lab	Laborant!2026
🏛️ Kafedra mudiri	head	Kafedra!2026

Yangi foydalanuvchilar ro‘yxatdan o‘tishda faqat Talaba rolini oladi. Rolni keyinchalik kafedra mudiri o‘zgartiradi.

Boshlang‘ich ma’lumotlar: 3 ta jihoz — Digital osiloskop (LAB-OSC-001), Spektrometr (LAB-SPC-002), 3D printer (LAB-3DP-003); demo talabaning sertifikati 6 oyga amal qiladi.

🧩 Rollar va ruxsatlar
Amaliyot	🎓 Talaba	🧑‍🔬 Laborant	🏛️ Kafedra mudiri
Jihozlarni ko‘rish	✅	✅	✅
Foydalanuvchilar ro‘yxati	❌	❌	✅
Sertifikatlarni ko‘rish	faqat o‘zini	barchasini	barchasini
Sertifikatni yangilash / tugatish	❌	✅	✅
Jihoz bandlash	✅	❌	❌
Bandlovlarni ko‘rish	faqat o‘zini	barchasini	barchasini
Bandlovni tasdiqlash / rad etish	❌	❌	✅
Jihozni berish / qaytarishni tasdiqlash	❌	✅	❌
Bandlovni bekor qilish	faqat o‘zini	❌	✅
Rollarni boshqarish, audit jurnali	❌	❌	✅

Qo‘shimcha qoidalar: kafedra mudiri o‘z rolini o‘zgartira olmaydi va tizimdagi oxirgi mudir roli olib tashlanmaydi.

🔁 Bandlov hayot sikli
Talaba bandlaydi
Kafedra mudiri tasdiqlaydi
Kafedra mudiri rad etadi
Laborant jihozni beradi
Laborant qaytarib oladi
Bekor qilish
Bekor qilish / sertifikatmuddati tugadi
Pending
Approved
Rejected
CheckedOut
Completed
Cancelled

ABAC shartlari (bandlovda va jihoz berishdan oldin serverda tekshiriladi):

foydalanuvchi roli — Talaba;
xavfsizlik instruktaji tugallangan;
sertifikat faol;
sertifikat muddati tugamagan.

Shart bajarilmasa API 403 va sababini qaytaradi; muddati o‘tgan sertifikat nofaol qilinadi va kelajakdagi Pending/Approved bandlovlar bekor qilinadi.

📡 API

Barcha himoyalangan so‘rovlar login orqali olingan LabReserve.Session cookie’sini talab qiladi. X-User-Id kabi sarlavhalar autentifikatsiya uchun ishlatilmaydi.

Autentifikatsiya — /api/auth
Metod	Yo‘l	Tavsif
POST	/register	Ro‘yxatdan o‘tish (faqat Talaba)
POST	/login	Kirish (totpCode — 2FA yoqilgan bo‘lsa)
GET	/me	Joriy foydalanuvchi
POST	/logout	Joriy sessiyadan chiqish
POST	/logout-all	Barcha qurilmalardan chiqish
POST	/email/verify	Emailni tasdiqlash
POST	/password/reset-request	Parolni tiklash so‘rovi
POST	/password/reset-confirm	Yangi parolni tasdiqlash
POST	/2fa/setup · /2fa/verify · /2fa/disable	TOTP 2FA boshqaruvi
GET	/google · /google/callback	Google OAuth 2.0
Jihozlar, bandlovlar va boshqaruv
Metod	Yo‘l	Kim	Tavsif
GET	/api/equipment	Barcha	Jihozlar ro‘yxati
GET	/api/bookings	Barcha	Bandlovlar (talaba — faqat o‘zinikini)
POST	/api/bookings?equipmentId={id}	Talaba	Yangi bandlov
PATCH	/api/bookings/{id}/approve	Mudir	Tasdiqlash
PATCH	/api/bookings/{id}/reject	Mudir	Rad etish ({ "reason": "..." })
PATCH	/api/bookings/{id}/check-out	Laborant	Jihozni berish
PATCH	/api/bookings/{id}/complete	Laborant	Yakunlash
PATCH	/api/bookings/{id}/cancel	Talaba / Mudir	Bekor qilish
GET	/api/users	Mudir	Foydalanuvchilar
PUT	/api/users/{id}/role	Mudir	Rolni o‘zgartirish
GET	/api/audit	Mudir	Audit jurnali
GET	/api/certificates	Laborant / Mudir	Sertifikatlar
POST	/api/students/{id}/certificate/renew	Laborant / Mudir	Sertifikatni yangilash
POST	/api/students/{id}/certificate/expire	Laborant / Mudir	Sertifikatni tugatish
Misol (cURL)
bash
# 1) Kirish (cookie faylga saqlanadi). HTTPS profilidan foydalaning: dotnet run --launch-profile https
curl -k -c cookies.txt -X POST https://localhost:7200/api/auth/login \
  -H "Content-Type: application/json" \
  -d '{"username":"student","password":"Sardor!Lab2026"}'

# 2) Jihozlar
curl -k -b cookies.txt https://localhost:7200/api/equipment

# 3) Bandlov yaratish (vaqt kelajakda bo‘lishi shart)
curl -k -b cookies.txt -X POST "https://localhost:7200/api/bookings?equipmentId=1" \
  -H "Content-Type: application/json" \
  -d '{"startAt":"2027-01-15T09:00:00Z","endAt":"2027-01-15T11:00:00Z"}'

Tavsiya etilgan sinov oqimi: talaba bandlaydi → mudir approve qiladi → laborant check-out, so‘ng complete qiladi. ABAC’ni sinash uchun laborant sessiyasida POST /api/students/student-1/certificate/expire, so‘ng talaba sifatida bandlashga urinib ko‘ring (403).

🔒 Xavfsizlik
Parollar: BCrypt (work factor 12); kamida 10 belgi va keng tarqalgan parollar ro‘yxatida bo‘lmasligi shart.
Sessiya: cookie LabReserve.Session — HttpOnly, Secure, SameSite=Lax; 32 baytli tasodifiy token, foydalanuvchi ID’si cookie’da saqlanmaydi. Mutlaq muddat — 8 soat, harakatsizlik — 30 daqiqa. Har login’da sessiya ID’si yangilanadi (session fixation’dan himoya).
Brute-force: 15 daqiqada 5 ta xato urinishdan so‘ng IP + login juftligi 15 daqiqaga bloklanadi (429).
2FA: TOTP; zaxira kodlar SHA-256 hash ko‘rinishida saqlanadi va faqat bir marta ishlaydi. Kod URL yoki loglarda ko‘rinmaydi.
Parolni tiklash: token tasodifiy, bir martalik, SHA-256 hash ko‘rinishida saqlanadi, 15 daqiqada tugaydi; so‘rov email mavjudligini oshkor qilmaydi.
Autorizatsiya: har bir RBAC/ABAC/obyekt qoidasi serverda tekshiriladi.
Audit: kirish, muvaffaqiyatsiz urinish, logout, rol o‘zgarishi va rad etilgan ruxsatlar vaqt, foydalanuvchi, IP va natija bilan yoziladi. Parol, token va secret’lar jurnalga tushmaydi.
Maxfiy ma’lumotlar: .env repoga kiritilmaydi; faqat bo‘sh .env.example saqlanadi.
🗂️ Loyiha tuzilmasi
text
Laboratory_Booking/
└── LaboratoryBooking/
    ├── Controllers/
    │   ├── AuthController.cs        # login, register, 2FA, Google OAuth, sessiya
    │   ├── BookingsController.cs    # bandlov hayot sikli
    │   ├── EquipmentController.cs   # jihozlar ro‘yxati
    │   └── DemoController.cs        # foydalanuvchilar, rollar, audit, sertifikatlar
    ├── Models/                      # Domain.cs (entity/enum), Dto.cs (request’lar)
    ├── Services/
    │   ├── AbacPolicyService.cs     # sertifikat asosidagi ruxsat qoidasi
    │   ├── RbacPolicyService.cs     # rol → ruxsat matritsasi
    │   ├── SessionService.cs        # server sessiyalari
    │   ├── SecurityDatabase.cs      # SQLite (Users, tokenlar, AuditEvents)
    │   ├── SecurityProtectionService.cs  # brute-force himoyasi
    │   ├── CertificateExpirationWorker.cs # fon xizmati (har 5 daqiqa)
    │   └── ...                      # OAuth state, one-time token, parol siyosati, email, audit
    ├── wwwroot/                     # frontend: index.html, app.js, styles.css
    ├── Program.cs                   # DI va middleware sozlamalari
    ├── appsettings.json
    └── .env.example
💾 Ma’lumotlarni saqlash va cheklovlar

Loyiha o‘quv/demo maqsadida yaratilgan, shuning uchun quyidagilarga e’tibor bering:

Ma’lumot	Saqlanishi	Server qayta ishga tushganda
Foydalanuvchilar, tokenlar, audit	SQLite (data/laboratory-booking.db)	✅ saqlanadi
Bandlovlar, jihozlar, sertifikatlar	Xotirada (InMemoryStore)	♻️ boshlang‘ich holatga qaytadi
Sessiyalar, brute-force hisoblagichi	Xotirada	♻️ yo‘qoladi (qayta login kerak)

Bu bitta server nusxasi uchun mo‘ljallangan; bir nechta nusxada (load balancer ortida) ishlatish uchun sessiya va bandlovlarni umumiy xotiraga ko‘chirish kerak.

🗺️ Rejalar
[ ] Bandlovlar, jihozlar va sertifikatlarni SQLite’ga ko‘chirish
[ ] Jihoz qo‘shish/tahrirlash (admin interfeysi)
[ ] Unit va integratsion testlar (xUnit)
[ ] Docker va CI/CD (GitHub Actions)
[ ] Email bildirishnomalar (tasdiqlash, eslatma)
[ ] Rate limiting’ni barcha endpointlarga kengaytirish
🤝 Hissa qo‘shish
Repozitoriyni fork qiling
Yangi branch oching: git checkout -b feature/yangi-imkoniyat
O‘zgarishlarni commit qiling va Pull Request yuboring
👨‍💻 Muallif

Sardor Jonimqulov — @SardorSanjarovich006

⭐ Loyiha foydali bo‘lsa, yulduzcha qo‘yishni unutmang!
