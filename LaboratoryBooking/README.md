# Laboratoriya jihozlarini band qilish

Variant 21 uchun ASP.NET Core 10 minimal Web API demo loyihasi.

## Rollar

- `student-1` - Talaba: JONIMQULOV SARDOR SANJAR O‘G‘LI
- `lab-1` - Laborant
- `head-1` - Kafedra mudiri

Demo autentifikatsiya uchun barcha himoyalangan so‘rovlarga `X-User-Id` sarlavhasini qo‘shing.

## Kirish va ro‘yxatdan o‘tish

Frontendda login ekrani ochiladi. Demo hisoblar:

- Talaba: `student` / `student123`
- Laborant: `lab` / `lab123`
- Kafedra mudiri: `head` / `head123`

Yangi foydalanuvchilar faqat Talaba rolida ro‘yxatdan o‘tishi mumkin.

Parollar bcrypt algoritmi bilan saqlanadi (bcrypt work factor: 12). API:

- `POST /api/auth/register`
- `POST /api/auth/login`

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

shartlari majburiy. Sertifikat muddati tugaganda avtomatik worker uni `IsActive = false` qiladi va kelajakdagi Pending/Approved bandlovlarni bekor qiladi.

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
