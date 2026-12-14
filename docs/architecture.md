# Xavfsizlik oqimlari va ma’lumotlar modeli

Diagrammalar ilovaning hozirgi implementatsiyasini ko‘rsatadi. Google client secret, parollar, TOTP secret va tokenlarning haqiqiy qiymatlarini log yoki repoga qo‘shmang.

## Parol bilan kirish

```mermaid
sequenceDiagram
    actor User as Foydalanuvchi
    participant UI as Brauzer UI
    participant API as Auth API
    participant Store as User/Session servislari
    participant DB as SQLite

    opt Yangi talaba hisobi
        User->>UI: Login, email va parolni kiritish
        UI->>API: POST /api/auth/register + role=Student
        API->>API: Rol va parol siyosatini tekshirish, yaroqsiz so‘rovni rad etish
        Note over API: Keyingi qadamlar faqat muvaffaqiyatli tekshiruvdan so‘ng bajariladi
        API->>API: BCrypt work factor 12 bilan xeshlash
        API->>Store: Talaba va nofaol boshlang‘ich sertifikat yaratish
        Store->>DB: Foydalanuvchini va sertifikatni saqlash
        API-->>UI: Hisob yaratildi, email tasdig‘i SMTP sozlamasiga bog‘liq
    end

    User->>UI: Login va parolni kiritish
    UI->>API: POST /api/auth/login + X-Requested-With
    API->>Store: Login bo‘yicha foydalanuvchini izlash
    Store->>DB: User va blok holatini o‘qish
    DB-->>Store: User yozuvi
    alt Hisob bloklangan yoki brute-force limiti to‘lgan
        API-->>UI: 401 / 429, sessiya berilmaydi
    else Parol noto‘g‘ri
        API->>Store: IP + normallashtirilgan login urinishini hisoblash
        API-->>UI: 401, limitga yetganda 429
    else Parol to‘g‘ri va TOTP yoqilgan
        UI->>API: TOTP yoki bir martalik backup kod bilan tasdiqlash
        API->>Store: TOTP time-step / backup hash tekshirish
        Store->>DB: Ishlatilgan TOTP step yoki backup holatini saqlash
        alt Kod yaroqsiz yoki qayta ishlatilgan
            API-->>UI: 401
        else Kod to‘g‘ri
            API->>Store: Yangi sessiya yaratish, avvalgisini bekor qilish
            Store->>DB: Tokenning SHA-256 hash’ini va sessiya muddatlarini saqlash
            API-->>UI: Set-Cookie LabReserve.Session (HttpOnly, Secure, SameSite=Lax)
        end
    else Parol to‘g‘ri va TOTP o‘chiq
        API->>Store: Yangi sessiya yaratish, avvalgisini bekor qilish
        Store->>DB: Tokenning SHA-256 hash’ini va sessiya muddatlarini saqlash
        API-->>UI: Set-Cookie LabReserve.Session (HttpOnly, Secure, SameSite=Lax)
    end
    UI->>API: Himoyalangan so‘rov va cookie yuboriladi
    API->>Store: Cookie tokenining hash’i bilan sessiyani tekshirish
    Store->>DB: Sessiya, idle va absolute expiry holatini tekshirish
    API-->>UI: Faqat faol sessiyaga ruxsat
```

Server sessiyasi mutlaq 8 soat, inactivity bo‘yicha 30 daqiqa amal qiladi. Xom cookie tokeni bazaga yozilmaydi.

## Google OAuth 2.0 + PKCE

```mermaid
sequenceDiagram
    actor User as Foydalanuvchi
    participant Browser as Brauzer
    participant API as Auth API
    participant Google as Google OAuth
    participant DB as SQLite

    User->>Browser: Google bilan kirish
    Browser->>API: GET /api/auth/google
    API->>API: State, nonce, code_verifier va S256 challenge yaratish
    API-->>Browser: 10 daqiqalik HttpOnly/Secure/Lax state cookie va Google'ga redirect
    Browser->>Google: Authorization Code + PKCE challenge, state, nonce
    Google-->>Browser: Callback code + state
    Browser->>API: GET /api/auth/google/callback?code&state + state cookie
    API->>API: Cookie va query state'ni constant-time solishtirib, pending flow'ni iste’mol qilish
    Note over API: Cookie callback boshida o‘chiriladi va state bir martalik
    alt Provider xatosi yoki state mos emas
        API->>DB: OAuth rad etish sababini audit qilish
        API-->>Browser: Lokal / sahifaga xato bilan redirect
    else State yaroqli
        API->>Google: Authorization code + code_verifier bilan token exchange
        Google-->>API: ID token
        API->>Google: Cached OpenID configuration/JWKS orqali imzoni tekshirish
        API->>API: RS256, issuer, audience, exp, nonce, email_verified tekshiruvlari
        alt Token/identity yaroqsiz
            API->>DB: Rad etish hodisasini audit qilish
            API-->>Browser: Lokal / sahifaga xato bilan redirect
        else Identity tasdiqlandi va hisob bloklanmagan
            API->>DB: Sessiyani yaratish, oldingi sessiyani bekor qilish
            API-->>Browser: Yangi LabReserve.Session cookie va lokal redirect
        end
    end
```

Google callback manzili `App__PublicBaseUrl` + `/api/auth/google/callback` bo‘lishi va Google Console’da aynan shu URI ruxsat etilgan bo‘lishi kerak. OAuth pending holati server xotirasida saqlanadi; cookie va query state bir foydalanuvchi brauzeriga oqimni bog‘laydi.

## TOTP 2FA

```mermaid
sequenceDiagram
    actor User as Foydalanuvchi
    participant UI as Brauzer UI
    participant API as Auth API
    participant DB as SQLite
    participant Authenticator as Authenticator ilovasi

    User->>UI: 2FA sozlashni boshlash
    UI->>API: POST /api/auth/2fa/setup
    alt 2FA allaqachon yoqilgan
        API-->>UI: Joriy TOTP talab qilinadi, eski secret o‘zgartirilmaydi
        User->>Authenticator: Joriy kodni ko‘rish
        UI->>API: Setup so‘rovi + joriy kod
        API->>DB: Saqlangan shifrlangan secretni o‘qish
    else 2FA hali yoqilmagan
        API->>API: Yangi TOTP secret yaratish
        API->>DB: AES-GCM bilan shifrlangan secretni saqlash
    end
    API-->>UI: QR data URL va otpauth URI
    UI-->>User: QR kodni ko‘rsatish
    User->>Authenticator: QR kodni skanerlash
    Authenticator-->>User: Vaqtga bog‘liq TOTP kodi
    User->>UI: Kodni tasdiqlash
    UI->>API: POST /api/auth/2fa/verify
    API->>DB: Kodni tekshirish va oxirgi qabul qilingan time-step’ni saqlash
    alt Kod noto‘g‘ri yoki step qayta ishlatilgan
        API-->>UI: 401, 2FA yoqilmaydi
    else Kod yaroqli
        API->>DB: 2FA yoqilgan holati va backup kodlarining hash’larini saqlash
        API-->>UI: 10 ta bir martalik backup kod (faqat shu javobda)
    end
    opt 2FA o‘chirish
        User->>UI: O‘chirish + joriy TOTP yuborish
        UI->>API: POST /api/auth/2fa/disable
        API->>DB: Kodni tekshirish va secret hamda backup hash’larini o‘chirish
        API-->>UI: 2FA o‘chirildi
    end
```

Parol reset’i TOTP holatini o‘zgartirmaydi. TOTP secret AES-GCM bilan himoyalanadi; `App__DataProtectionKey` Base64 formatidagi 32 bayt kalit bo‘lib, qayta ishga tushishlarda o‘zgarmas bo‘lishi kerak.

## Parolni tiklash

```mermaid
sequenceDiagram
    actor User as Foydalanuvchi
    participant Browser as Brauzer
    participant API as Auth API
    participant Email as SMTP / Email
    participant DB as SQLite

    User->>Browser: Email manzilini kiritish
    Browser->>API: POST /api/auth/password/reset-request
    alt SMTP sozlanmagan
        API-->>Browser: 503 — reset email yuborish sozlanmagan
    else SMTP sozlangan
        API->>DB: Email bo‘yicha userni izlash
        alt Email hisobga tegishli
            API->>API: Tasodifiy reset token yaratish
            API->>DB: Faqat token SHA-256 hash’i, user, 15 daqiqalik expiry saqlash
            API->>Email: Reset havolasini yuborish
        else Email hisobga tegishli emas
            Note over API: Token yaratilmaydi, hisob mavjudligini oshkor qilmaslik
        end
        API-->>Browser: Bir xil umumiy javob
    end
    User->>Browser: Email havolasidagi token va yangi parolni yuborish
    Browser->>API: POST /api/auth/password/reset-confirm
    API->>DB: Token hash’i, expiry va ishlatilmagan holatini tekshirish
    API->>API: Parol siyosatini tekshirish
    alt Token yoki parol yaroqsiz
        API-->>Browser: Xato, parol o‘zgarmaydi
    else Token yaroqli
        API->>DB: Tokenni bir marta iste’mol qilish va BCrypt hash’ni yangilash
        API->>DB: Foydalanuvchining barcha sessiyalarini bekor qilish
        Note over API,DB: Yoqilgan TOTP o‘zgarishsiz qoladi
        API-->>Browser: Parol tiklandi
    end
```

Email tasdiqlash uchun alohida `EmailVerificationTokens` jadvali, SHA-256 token hash’i va 30 daqiqalik amal qilish muddati ishlatiladi.

## ER diagramma

```mermaid
erDiagram
    Users {
        string Id PK
        string Username
        string FullName
        string PasswordHash
        int Role
        string Email
        bool EmailVerified
        string GoogleSubject
        string TotpSecret "AES-GCM ciphertext"
        bool IsTotpEnabled
        string BackupCodeHashes
        int LastTotpStep
        bool IsBlocked
    }
    Roles {
        int Id PK
        string Name UK
    }
    Permissions {
        int Id PK
        string Name UK
    }
    RolePermissions {
        int RoleId PK, FK
        int PermissionId PK, FK
    }
    Sessions {
        string TokenHash PK
        string SessionId UK
        string UserId FK
        datetime CreatedAt
        datetime ExpiresAt
        datetime LastActivityAt
    }
    Certificates {
        string StudentId PK, FK
        bool SafetyInstructionCompleted
        datetime IssuedAt
        datetime ExpiresAt
        bool IsActive
    }
    Equipment {
        int Id PK
        string Name
        string InventoryNumber UK
        string Laboratory
        bool IsAvailable
    }
    Bookings {
        string Id PK
        int EquipmentId FK
        string StudentId FK
        datetime StartAtUtc
        datetime EndAtUtc
        int Status
        datetime CreatedAtUtc
        string RejectionReason
    }
    AuditEvents {
        int Id PK
        datetime OccurredAt
        string UserId "nullable"
        string IpAddress
        string Action
        string Outcome
        string Detail
    }
    PasswordResetTokens {
        string TokenHash PK
        string UserId FK
        datetime ExpiresAt
        bool Consumed
    }
    EmailVerificationTokens {
        string TokenHash PK
        string UserId FK
        datetime ExpiresAt
        bool Consumed
    }

    Roles ||--o{ RolePermissions : grants
    Permissions ||--o{ RolePermissions : assigned
    Users ||--o{ Sessions : owns
    Users ||--o| Certificates : has
    Users ||--o{ Bookings : requests
    Equipment ||--o{ Bookings : reserved
    Users ||--o{ PasswordResetTokens : requests
    Users ||--o{ EmailVerificationTokens : verifies
```

`Users.Role` enum sifatida saqlanadi; `Roles.Name` bilan moslashtirish ilova darajasida amalga oshadi, fizik foreign key emas. `AuditEvents.UserId` nullable va jadvalda foreign key cheklovi yo‘q. OAuth pending state SQLite’da saqlanmaydi. Sessiya, reset va email-verification tokenlarining bazada ko‘rsatilgan `TokenHash` qiymatlari xom token emas.
