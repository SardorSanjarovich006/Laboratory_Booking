# Laboratoriya jihozlarini band qilish

Variant 21 uchun ASP.NET Core 10 minimal Web API demo loyihasi.

## Rollar

- `student-1` - Talaba: JONIMQULOV SARDOR SANJAR O‘G‘LI
- `lab-1` - Laborant
- `head-1` - Kafedra mudiri

Barcha API endpointlar uchun fallback siyosat autentifikatsiyani talab qiladi. Markaziy session authentication handler `LabReserve.Session` cookie’sini tekshiradi; RBAC ruxsatlari authorization policy orqali SQLite’dagi rol-ruxsatlar matritsasidan olinadi. Faqat ro‘yxatdan o‘tish, login, Google OAuth, parolni tiklash, email tasdiqlash endpointlari va statik fayllar anonim. `X-User-Id` sarlavhasi autentifikatsiya uchun ishlatilmaydi.

## Kirish va ro‘yxatdan o‘tish

Frontendda login ekrani ochiladi. Seed hisoblarining login nomlari:

- Talaba: `student`
- Laborant: `lab`
- Kafedra mudiri: `head`

Parollarni `.env` faylida `SEED__StudentPassword`, `SEED__LabAssistantPassword` va `SEED__DepartmentHeadPassword` orqali belgilang. Berilmagan parollar foydalanuvchilar jadvali birinchi marta seed qilinganda tasodifiy yaratiladi va konsolga faqat o‘sha bir marta chiqariladi.

Yangi foydalanuvchilar faqat Talaba rolida ro‘yxatdan o‘tishi mumkin.

Parollar BCrypt work factor 12 bilan hash qilinadi va SQLite `Users.PasswordHash` ustunida saqlanadi. Email unikaldir; lokal email tasdiqlanmaguncha Google hisobiga bog‘lanmaydi. API:

- `POST /api/auth/register`
- `POST /api/auth/login`
- `POST /api/auth/email/verify`

Parol kamida 10 belgi bo‘lishi, keng tarqalgan parollar ro‘yxatida bo‘lmasligi va login/email qismini o‘z ichiga olmasligi kerak. Ro‘yxat `Resources/common-passwords.txt` faylidan ilova ishga tushganda bir marta xotiraga yuklanadi; bo‘sh qatorlar va `#` bilan boshlangan izohlar e’tiborga olinmaydi. Repodagi ro‘yxat 14 ta boshlang‘ich namunadan iborat; production’da tashkilotingiz tasdiqlagan to‘liq ro‘yxat bilan almashtiring. SQLite faylining standart joyi `laboratory-booking.db`; `Database__Path` bilan o‘zgartirish mumkin.

SQLite `Users`, `Equipment`, `Certificates`, `Bookings`, `Sessions`, `Roles`, `Permissions` va `RolePermissions` jadvallarini saqlaydi. Bo‘sh ma’lumotlar bazasida jihozlar, boshlang‘ich talaba sertifikati va mavjud rol-ruxsatlar matritsasi seed qilinadi. Yangi jadvallar mavjud DB’ga avtomatik qo‘shiladi.

## ABAC: xavfsizlik instruktaji

Formal qoida:

`ruxsat = (rol="Talaba") VA (sertifikat.instruktaj=true) VA (sertifikat.faol=true) VA (sertifikat.muddat > hozir)`

Bu shart bandlov yaratishda, tasdiqlashda va laborant jihozni talaba qo‘liga berishidan oldin serverda tekshiriladi. Sertifikat muddati tugaganda u nofaol qilinadi, `Pending` va `Approved` bandlovlar bekor qilinadi; lazy tekshiruv ham, fon workeri ham hodisani auditga yozadi. Sertifikat yangilanganda yangi muddat hozirdan keyin va ko‘pi bilan 12 oy bo‘lishi shart. Talabaning instruktaji tugallanmagan bo‘lsa, API `403` va sababini qaytaradi.

## Google OAuth 2.0

Google Cloud Console’da Web application OAuth client yarating va callback URI sifatida quyidagini qo‘shing:

`http://localhost:5090/api/auth/google/callback`

Muhit o‘zgaruvchilari:

- `GoogleOAuth__ClientId`
- `GoogleOAuth__ClientSecret`

PowerShell:

```powershell
$env:GoogleOAuth__ClientId = "<GOOGLE_CLIENT_ID>"
$env:GoogleOAuth__ClientSecret = "<GOOGLE_CLIENT_SECRET>"
dotnet run --urls http://localhost:5090
```

Oqim Authorization Code + PKCE (S256), `openid email profile` scope, bir martalik `state` va `nonce`, Google JWKS imzosi, RS256 algoritmi, issuer, audience, lifetime va `email_verified` tekshiruvini ishlatadi. Faqat tasdiqlangan Google email mavjud hisobga ulanadi; lokal email ham avval tasdiqlangan bo‘lishi shart.

## Brute-force, 2FA va parolni tiklash

- 15 daqiqa ichida 5 marta noto‘g‘ri login urinishidan keyin IP va normallashtirilgan login kombinatsiyasi 15 daqiqaga bloklanadi; beshinchi urinishning javobi `429` bo‘ladi.
- TOTP 2FA:
  - `POST /api/auth/2fa/setup`
  - `POST /api/auth/2fa/verify`
  - `POST /api/auth/2fa/disable`
- 2FA qayta sozlash uchun `setup` endpoint joriy TOTP kodini talab qiladi; parol tiklash yoqilgan 2FA'ni o‘chirmaydi.
- TOTP kodining vaqt qadami saqlanadi; ishlatilgan yoki undan eski qadam qayta qabul qilinmaydi.
- TOTP secret SQLite'da AES-GCM bilan shifrlanadi. `App__DataProtectionKey` `.env`da Base64 formatidagi 32 bayt kalit bo‘lishi kerak va ilova qayta ishga tushganda o‘zgarmasligi lozim. Eski ochiq secretlar birinchi ishga tushishda shu kalit bilan shifrlanadi.
- QR kod server ichida yaratiladi; secret uchinchi tomon QR xizmatiga yuborilmaydi.
- Login TOTP uchun kodni request body’dagi `totpCode` maydonida yuboradi; kod URL yoki loglarda ko‘rinmaydi.
- 2FA yoqilganda bir martalik 10 ta zaxira kod ko‘rsatiladi. Ularning SHA-256 hash’lari saqlanadi; ishlatilgan kod qayta qabul qilinmaydi.
- Parolni tiklash:
  - `POST /api/auth/password/reset-request`
  - `POST /api/auth/password/reset-confirm`

Reset so‘rovi email mavjudligini oshkor qilmaydi. Token tasodifiy, bir martalik, SQLite’da faqat SHA-256 hash ko‘rinishida saqlanadi va 15 daqiqada tugaydi. Yangi parol ham parol siyosatidan o‘tadi.

## Xavfsiz sessiya

- Cookie: `LabReserve.Session`
- `HttpOnly`, `Secure`, `SameSite=Lax`
- Cookie ichida tasodifiy 32 bayt sessiya tokeni bo‘ladi; SQLite `Sessions` jadvalida uning faqat SHA-256 hash’i saqlanadi. Foydalanuvchi ID’si cookie ichida saqlanmaydi.
- Mutlaq muddat 8 soat; 30 daqiqa harakatsizlikdan keyin ham sessiya tugaydi.
- Har muvaffaqiyatli login yoki Google callbackida eski sessiya bekor qilinib, yangi sessiya ID bilan almashtiriladi.
- `/api/auth/logout` bitta sessiyani, `/api/auth/logout-all` barcha qurilmalardagi sessiyalarni bekor qiladi.

## CSRF va security header'lar

`POST`, `PUT`, `PATCH` va `DELETE` so‘rovlari `X-Requested-With: XMLHttpRequest` sarlavhasini yuborishi shart; aks holda API `403` qaytaradi. Frontenddagi umumiy API chaqiruvi bu sarlavhani avtomatik qo‘shadi. `GET`, `HEAD` va `OPTIONS` so‘rovlari bundan mustasno.

Javoblar `Content-Security-Policy` (`script-src 'self'`, TOTP QR uchun `img-src data:`), `X-Content-Type-Options`, `Referrer-Policy` va frame cheklovlarini o‘z ichiga oladi. Production muhitida HTTPS so‘rovlariga HSTS (`max-age=31536000; includeSubDomains`) qo‘shiladi.

## Ruxsatlar matritsasi

| Endpoint/amaliyot | Talaba | Laborant | Kafedra mudiri |
|---|---|---|---|
| Jihozlarni ko‘rish | Ha | Ha | Ha |
| Foydalanuvchilar ro‘yxati | Yo‘q | Yo‘q | Ha |
| Sertifikatlarni ko‘rish | Faqat o‘zini | Barchasini | Barchasini |
| Sertifikatni yangilash/tugatish | Yo‘q | Ha | Ha |
| Jihoz bandlash | Ha | Yo‘q | Yo‘q |
| Bandlovni ko‘rish | Faqat o‘zini | Barchasini | Barchasini |
| Bandlovni tasdiqlash/rad etish | Yo‘q | Yo‘q | Ha |
| Jihozni berish/qaytarishni tasdiqlash | Yo‘q | Ha | Yo‘q |
| Bandlovni bekor qilish | Faqat o‘zini | Yo‘q | Ha |
| Rollar, foydalanuvchi bloklovi va sessiyalarni boshqarish; audit jurnalini ko‘rish | Yo‘q | Yo‘q | Ha |

Barcha himoyalangan endpointlar markaziy authentication handler orqali serverdagi cookie sessiyasini tekshiradi; endpoint ruxsatlari authorization policy’larda belgilanadi. `X-User-Id` sarlavhasi ruxsat beruvchi sifatida ishlatilmaydi.

Obyekt darajasidagi tekshiruv:

- Talaba faqat o‘z `StudentId` bandlovlari va sertifikatini ko‘ra oladi/bekor qila oladi.
- Bandlov holatlari mumkin bo‘lgan ketma-ketlikda o‘zgaradi: `Pending -> Approved -> CheckedOut -> Completed`.
- `Pending` bandlov kafedra mudiri tomonidan `Rejected` qilinishi mumkin.
- Kafedra mudiri o‘z rolini o‘zgartira olmaydi; oxirgi mudir rolini olib tashlash ham taqiqlanadi.

Har bir rol/obyekt qoidasi serverda tekshiriladi. Himoyalangan endpointlarda `X-User-Id` e’tiborga olinmaydi.

## Foydalanuvchi va sessiyalarni boshqarish

Kafedra mudiri foydalanuvchilar sahifasidan hisobni bloklashi yoki blokdan chiqarishi, faol sessiyalarini ko‘rishi va tanlangan sessiyani bekor qilishi mumkin. Bloklash SQLite tranzaksiyasida hisob holatini saqlaydi va shu foydalanuvchining barcha sessiyalarini bekor qiladi; login va yangi sessiya yaratish bloklangan hisob uchun rad etiladi. O‘zini bloklash va tizimdagi oxirgi faol kafedra mudirini bloklash mumkin emas.

- `POST /api/users/{userId}/block`
- `POST /api/users/{userId}/unblock`
- `GET /api/users/{userId}/sessions`
- `DELETE /api/users/{userId}/sessions/{sessionId}`

Sessiya ro‘yxatida token yoki uning hash’i qaytarilmaydi. Bloklash, blokdan chiqarish, sessiyalarni ko‘rish va bekor qilish audit jurnaliga yoziladi.

## Audit va maxfiy sozlamalar

Kirish, muvaffaqiyatsiz urinish, logout, rol o‘zgarishi, foydalanuvchi bloklovi, sessiya boshqaruvi va ruxsat rad etilishi SQLite `AuditEvents` jadvaliga vaqt, foydalanuvchi, IP, amal va natija bilan yoziladi. Audit jadvaliga parol, sessiya/reset tokeni yoki OAuth secret kiritilmaydi.

Maxfiy qiymatlarni `LaboratoryBooking/.env` fayliga yozing; u `.gitignore`da. Maxfiy sozlamalar uchun `.env.example`da qiymatlar bo‘sh qoldirilgan:

```text
GoogleOAuth__ClientId=...
GoogleOAuth__ClientSecret=...
App__DataProtectionKey=
SEED__StudentPassword=
SEED__LabAssistantPassword=
SEED__DepartmentHeadPassword=
Smtp__Host=...
Smtp__Port=587
Smtp__Username=...
Smtp__Password=...
Smtp__From=...
App__PublicBaseUrl=https://your-host
```

Kalit yaratish uchun PowerShell'da:

```powershell
$rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
$bytes = New-Object byte[] 32
$rng.GetBytes($bytes)
[Convert]::ToBase64String($bytes)
$rng.Dispose()
```

Natijani faqat `.env` faylidagi `App__DataProtectionKey`ga joylang; yo‘qolsa yoki o‘zgarsa saqlangan TOTP secretlarini ochib bo‘lmaydi.

Google OAuth uchun Google Cloud’dagi redirect URI `https://your-host/api/auth/google/callback` bilan mos bo‘lishi kerak. Parol tiklash va email tasdiqlash ishlashi uchun SMTP sozlamalari shart.

## Ishga tushirish

```powershell
cd D:\FB-1\LaboratoryBooking
dotnet run
```

API OpenAPI sxemasini `/openapi/v1.json` manzilida ko‘rish mumkin.

## ABAC qoidasi

Talaba jihoz band qila olishi uchun:

- talaba roli bo‘lishi;
- xavfsizlik instruktaji o‘tganligi;
- sertifikat faol bo‘lishi;
- sertifikatning amal qilish muddati tugamagan bo‘lishi;

shartlari majburiy. Sertifikat muddati o‘tgan bo‘lsa, jihoz bandlash/olish so‘rovi ruxsatni darhol rad etadi, sertifikatni nofaol qiladi va kelajakdagi Pending/Approved bandlovlarni bekor qiladi. Fon workeri ham har 5 daqiqada muddati o‘tgan sertifikatlarni skanerlab, ruxsatni o‘chiradi.

## API oqimi

1. `GET /api/users`
2. `GET /api/equipment`
3. `POST /api/bookings?equipmentId=1`
4. `PATCH /api/bookings/{id}/approve` (kafedra mudiri sessiyasi)
5. `PATCH /api/bookings/{id}/check-out` (laborant sessiyasi)
6. `PATCH /api/bookings/{id}/complete` (laborant sessiyasi)

## Sertifikatni sinovdan o‘tkazish

- Muddati tugatish: `POST /api/students/student-1/certificate/expire`
- Yangilash: `POST /api/students/student-1/certificate/renew`
- Ikkala so‘rovni laborant yoki kafedra mudiri sessiyasida yuboring.
