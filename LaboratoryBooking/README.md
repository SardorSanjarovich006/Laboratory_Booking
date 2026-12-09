# Laboratoriya jihozlarini band qilish

Variant 21 uchun ASP.NET Core 10 minimal Web API demo loyihasi.

## Rollar

- `student-1` - Talaba: JONIMQULOV SARDOR SANJAR O‘G‘LI
- `lab-1` - Laborant
- `head-1` - Kafedra mudiri

Barcha himoyalangan so‘rovlar login orqali berilgan server sessiya cookie’sini talab qiladi. `X-User-Id` sarlavhasi autentifikatsiya uchun ishlatilmaydi.

## Kirish va ro‘yxatdan o‘tish

Frontendda login ekrani ochiladi. Demo hisoblar:

- Talaba: `student` / `student123`
- Laborant: `lab` / `lab123`
- Kafedra mudiri: `head` / `head123`

Yangi foydalanuvchilar faqat Talaba rolida ro‘yxatdan o‘tishi mumkin.

Parollar bcrypt algoritmi bilan saqlanadi (bcrypt work factor: 12). API:

- `POST /api/auth/register`
- `POST /api/auth/login`

## ABAC: xavfsizlik instruktaji

Talaba jihozni faqat xavfsizlik instruktajidan o‘tgan va sertifikati faol, berilgan hamda muddati tugamagan bo‘lsa band qila oladi. Bu shart bandlov yaratishda ham, laborant jihozni talaba qo‘liga berishidan oldin ham serverda tekshiriladi. Talabaning instruktaji tugallanmagan bo‘lsa, API `403` va sababini qaytaradi.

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

Oqim Authorization Code + PKCE (S256), tasodifiy `state` va `nonce`, Google JWKS orqali imzo tekshiruvi hamda issuer, audience, lifetime va nonce tekshiruvini ishlatadi.

## Brute-force, 2FA va parolni tiklash

- 5 marta noto‘g‘ri login urinishidan keyin hisob/IP kombinatsiyasi 15 daqiqaga bloklanadi.
- TOTP 2FA:
  - `POST /api/auth/2fa/setup`
  - `POST /api/auth/2fa/verify`
  - `POST /api/auth/2fa/disable`
- Login TOTP uchun `totpCode` query parametri bilan yuborilishi mumkin:
  `POST /api/auth/login?totpCode=123456`
- Parolni tiklash:
  - `POST /api/auth/password/reset-request`
  - `POST /api/auth/password/reset-confirm`

Demo rejimida reset token javobda qaytariladi (`DemoPasswordReset=true`). Production uchun reset tokenni HTTP javobda qaytarmasdan emailga yuborish va `DemoPasswordReset=false` o‘rnatish kerak.

## Xavfsiz sessiya

- Cookie: `LabReserve.Session`
- `HttpOnly`, `Secure`, `SameSite=Strict`
- Sessiya identifikatori tasodifiy 32 bayt token; foydalanuvchi ID’si cookie ichida saqlanmaydi.
- Muddati 8 soat; `/api/auth/me` muddati tugagan yoki bekor qilingan tokenni rad etadi.
- Har muvaffaqiyatli login yoki Google callbackida eski sessiya bekor qilinib, yangi sessiya ID bilan almashtiriladi.
- `/api/auth/logout` server sessiyasini bekor qiladi va cookie’ni o‘chiradi.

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

Barcha himoyalangan endpointlar serverdagi cookie sessiyasini tekshiradi. `X-User-Id` sarlavhasi ruxsat beruvchi sifatida ishlatilmaydi.

Obyekt darajasidagi tekshiruv:

- Talaba faqat o‘z `StudentId` bandlovlari va sertifikatini ko‘ra oladi/bekor qila oladi.
- Bandlov holatlari mumkin bo‘lgan ketma-ketlikda o‘zgaradi: `Pending -> Approved -> CheckedOut -> Completed`.
- `Pending` bandlov kafedra mudiri tomonidan `Rejected` qilinishi mumkin.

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
4. `PATCH /api/bookings/{id}/approve` (`X-User-Id: head-1`)
5. `PATCH /api/bookings/{id}/check-out` (`X-User-Id: lab-1`)
6. `PATCH /api/bookings/{id}/complete` (`X-User-Id: lab-1`)

## Sertifikatni sinovdan o‘tkazish

- Muddati tugatish: `POST /api/students/student-1/certificate/expire`
- Yangilash: `POST /api/students/student-1/certificate/renew`
- Ikkala so‘rov uchun `X-User-Id: lab-1` yoki `head-1` sarlavhasini ishlating.
