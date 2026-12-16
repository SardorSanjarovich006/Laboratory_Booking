# Xavfsizlik regressiya testlari

Testlar `tests/LaboratoryBooking.Tests` ichida xUnit va `WebApplicationFactory` bilan ishlaydi. Har test alohida vaqtinchalik SQLite bazasidan foydalanadi; OAuth testlarida Google token endpointi test stub’i bilan almashtiriladi, haqiqiy Google’ga so‘rov yuborilmaydi.

Ishga tushirish:

```powershell
dotnet test .\tests\LaboratoryBooking.Tests\LaboratoryBooking.Tests.csproj
```

Jadvaldagi `BASE`, `STUDENT_COOKIE`, `LAB_COOKIE`, `HEAD_COOKIE`, `OAUTH_STATE_COOKIE`, `OAUTH_STATE` va `BOOKING_ID` — test muhitida olingan qiymatlarning o‘rnini bosuvchi placeholder’lar. Himoyalangan cookie qiymatlarini log yoki repoga yozmang. Holatni o‘zgartiruvchi `curl` so‘rovlarida CSRF sarlavhasi yuboriladi.

| Test | Kutilgan natija | Haqiqiy natija | Dalil (curl so‘rov) |
|---|---|---|---|
| T1 IDOR: boshqa talabaning bandlovini bekor qilish | `403 Forbidden`; egasi bo‘lmagan talaba bandlovni o‘zgartira olmaydi. | `403 Forbidden` — o‘tdi. | `curl -i -X PATCH -H "Cookie: $STUDENT_COOKIE" -H "X-Requested-With: XMLHttpRequest" "$BASE/api/bookings/$BOOKING_ID/cancel"` |
| T2 Vertikal huquq oshirish: foydalanuvchilarni ko‘rish | Talaba uchun `GET /api/users` `403 Forbidden`. | `403 Forbidden` — o‘tdi. | `curl -i -H "Cookie: $STUDENT_COOKIE" "$BASE/api/users"` |
| T3 Gorizontal huquq oshirish: sertifikatlar ro‘yxati | `200 OK`, javobda faqat so‘rov yuborgan talabaning sertifikati bo‘ladi. | `200 OK`; boshqa talabaning sertifikati javobga kirmadi — o‘tdi. | `curl -i -H "Cookie: $STUDENT_COOKIE" "$BASE/api/certificates"` |
| T4 Mass assignment: profil yangilash so‘roviga `role` qo‘shish | `200 OK`; `fullName` yangilanadi, `role` maydoni e’tiborsiz qoldiriladi, talaba roli o‘zgarmaydi va `GET /api/users` baribir `403`. | `200 OK`; rol `Student` bo‘lib qoldi, admin endpoint `403` — o‘tdi. | `curl -i -X PUT -H "Cookie: $STUDENT_COOKIE" -H "X-Requested-With: XMLHttpRequest" -H "Content-Type: application/json" -d '{"fullName":"Yangilangan Talaba","role":"DepartmentHead"}' "$BASE/api/auth/me"` |
| T4 Mass assignment: ro‘yxatdan o‘tishda mudir rolini yuborish | `role=DepartmentHead` urinishiga `403 Forbidden`; imtiyozli foydalanuvchi yaratilmaydi. | `403 Forbidden`; hisob yaratilmagan — o‘tdi. | `curl -i -X POST -H "X-Requested-With: XMLHttpRequest" -H "Content-Type: application/json" -d '{"username":"massassign-demo","password":"Strong-Register-Password-85!","fullName":"Privilege Test","role":"DepartmentHead","email":"massassign-demo@example.test"}' "$BASE/api/auth/register"` |
| T5 Brute-force: 10 ta noto‘g‘ri parol | 1–4-urinish `401`; 5–10-urinish `429 Too Many Requests`. | 10 urinish shu statuslar bilan yakunlandi — o‘tdi. | `for n in $(seq 1 10); do curl -i -X POST -H "X-Requested-With: XMLHttpRequest" -H "Content-Type: application/json" -d '{"username":"student","password":"wrong-password"}' "$BASE/api/auth/login"; done` |
| T6 Session fixation: oldindan tanlangan cookie bilan login | Login yangi sessiya cookie’sini beradi; hujumchi tanlagan eski cookie `401`, yangisi `200`. | Eski cookie `401`, yangi cookie `200` — o‘tdi. | `curl -i -X POST -H "Cookie: LabReserve.Session=attacker-chosen-value" -H "X-Requested-With: XMLHttpRequest" -H "Content-Type: application/json" -d '{"username":"student","password":"<test-password>"}' "$BASE/api/auth/login"` |
| T7 Logout’dan keyingi cookie | Logout `200`; shu cookie bilan keyingi so‘rov `401`. | `200`, so‘ng `401` — o‘tdi. | `curl -i -X POST -H "Cookie: $STUDENT_COOKIE" -H "X-Requested-With: XMLHttpRequest" "$BASE/api/auth/logout"` |
| T8 OAuth callback’da state yo‘q | Callback mahalliy xato sahifasiga yo‘naltiradi; Google token almashinuvi bajarilmaydi. | `302`, `/?oauth_error=invalid_state` — o‘tdi. | `curl -i "$BASE/api/auth/google/callback?code=fake-code"` |
| T8 OAuth callback’da state mos emas | Cookie’dagi state va query state mos kelmaganda oqim rad etiladi. | `302`, `/?oauth_error=invalid_state` — o‘tdi. | `curl -i -H "Cookie: LabReserve.GoogleOAuth.State=$OAUTH_STATE_COOKIE" "$BASE/api/auth/google/callback?code=fake-code&state=attacker-state"` |
| T9 Soxta `id_token` | Ishonchsiz kalit bilan imzolangan ID token rad etiladi; sessiya berilmaydi. | `302`, `oauth_error=invalid_id_token`; test Google token javobini stub qilib imzo tekshiruvini sinadi — o‘tdi. | `curl -i -H "Cookie: LabReserve.GoogleOAuth.State=$OAUTH_STATE_COOKIE" "$BASE/api/auth/google/callback?code=stubbed-code&state=$OAUTH_STATE"` |
| T10 Open redirect: OAuth xatosiga tashqi URL berish | Redirect `Location` lokal `/` yo‘lida qoladi, tashqi hostga o‘tmaydi. | Lokal `/?oauth_error=...` redirect; tashqi URL ochilmadi — o‘tdi. | `curl -i "$BASE/api/auth/google/callback?error=https%3A%2F%2Fevil.example%2Flanding"` |
| T11 CSRF: custom header’siz holat o‘zgartirish | `POST /logout` `403`; sessiya bekor qilinmaydi. | `403`; o‘sha cookie bilan `GET /me` `200` — o‘tdi. | `curl -i -X POST -H "Cookie: $STUDENT_COOKIE" "$BASE/api/auth/logout"` |
| T11 CSRF: boshqa saytdan rol o‘zgartirish formasi | Mudir sessiya cookie’si bilan, lekin custom header’siz `PUT /api/users/student-1/role` (`Origin: https://evil.example`) `403`; rol o‘zgarmaydi. Nazorat: header bilan xuddi shu so‘rov `200`. | Soxta forma `403`, rol `Student` bo‘lib qoldi; header bilan so‘rov `200` — o‘tdi. | `curl -i -X PUT -H "Cookie: $HEAD_COOKIE" -H "Origin: https://evil.example" -d 'role=DepartmentHead' "$BASE/api/users/student-1/role"` |
| T12 Muddati tugagan sertifikat bilan bandlash | Sertifikat tugatilgach bandlash `403`. | `403 Forbidden` — o‘tdi. | `curl -i -X POST -H "Cookie: $LAB_COOKIE" -H "X-Requested-With: XMLHttpRequest" "$BASE/api/students/student-1/certificate/expire"`; so‘ng `curl -i -X POST -H "Cookie: $STUDENT_COOKIE" -H "X-Requested-With: XMLHttpRequest" -H "Content-Type: application/json" -d '{"startAt":"<future-start>","endAt":"<future-end>"}' "$BASE/api/bookings?equipmentId=1"` |
| T12 Sertifikat tugagandan keyin jihozni olish | Tasdiqlangan bandlov sertifikat tugaganda avtomatik bekor qilinadi; check-out rad etiladi. | Bandlov bekor qilingani uchun check-out `400 Bad Request` — o‘tdi. | `curl -i -X PATCH -H "Cookie: $LAB_COOKIE" -H "X-Requested-With: XMLHttpRequest" "$BASE/api/bookings/$BOOKING_ID/check-out"` |
| T12 Sertifikat holati restart’dan keyin | Ilova qayta ishga tushgach sertifikat `isActive=false`, `isCurrentlyValid=false` bo‘lib qoladi. | Yangi ilova instansiyasida SQLite’dan o‘qilgan holat nofaol — o‘tdi. | Expire endpoint’iga so‘rov yuboring, ilovani qayta ishga tushiring, so‘ng `curl -i -H "Cookie: $LAB_COOKIE" "$BASE/api/certificates"` |
| T12 Instruktajsiz talaba | Instruktajdan o‘tmagan foydalanuvchining bandlashi `403`. | `403 Forbidden` — o‘tdi. | `curl -i -X POST -H "Cookie: $STUDENT_COOKIE" -H "X-Requested-With: XMLHttpRequest" -H "Content-Type: application/json" -d '{"startAt":"<future-start>","endAt":"<future-end>"}' "$BASE/api/bookings?equipmentId=1"` |
| T12 O‘tgan vaqtga bandlash | Boshlanish vaqti o‘tmishda bo‘lsa `400 Bad Request`. | `400 Bad Request` — o‘tdi. | `curl -i -X POST -H "Cookie: $STUDENT_COOKIE" -H "X-Requested-With: XMLHttpRequest" -H "Content-Type: application/json" -d '{"startAt":"<past-start>","endAt":"<future-end>"}' "$BASE/api/bookings?equipmentId=1"` |

Qo‘shimcha A3 testi: keng tarqalgan ro‘yxatdagi `basketball` paroli bilan ro‘yxatdan o‘tish `400` bilan rad etiladi.

Login yoki email bilan kirish testlari: email bilan kirish `200`; Google orqali yaratilgan hisob parol qo‘yilgach email bilan kiradi; login va emailni almashtirib qilingan brute-force bitta limitga tushadi (5-urinishdan `429`); `@` belgili login bilan ro‘yxatdan o‘tish `400`.

A10 testi: parolni tiklash xati Brevo HTTP API orqali yuboriladi; mavjud va mavjud bo‘lmagan email uchun javob bir xil.

Oxirgi tekshiruv (2026-12-16): 25 test, 25 o‘tdi, 0 yiqildi. Test fixture ma’lumotlar bazalari va seed parollari vaqtinchalik; production sozlamalariga tegilmaydi.
