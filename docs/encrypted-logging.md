# Encrypted audit logging / لاگ ممیزی رمزنگاری‌شده

This guide describes the app-wide encrypted logging system on `integration/v1`.
The WPF app stores **only the owner public key**. The RSA private key stays offline with the owner and is never committed, bundled, or imported into the application.

این راهنما سامانه لاگ رمزنگاری‌شده را توضیح می‌دهد. برنامه فقط **کلید عمومی** را نگه می‌دارد. کلید خصوصی نزد مالک می‌ماند و هرگز وارد مخزن، برنامه یا تنظیمات نمی‌شود.

## Architecture / معماری

1. A structured JSON payload is built in memory: event id, UTC timestamp, level, category, actor user/role, operation, entity type/id, correlation id, duration, outcome, safe context, and exception details when present.
2. Secrets are scrubbed **before** encryption (`password`, tokens, API keys, connection-string passwords, labeled national-id patterns).
3. Hybrid encryption from built-in `System.Security.Cryptography`:
   - fresh 256-bit AES-GCM content key (CEK) and 96-bit nonce per record
   - AES-256-GCM ciphertext + 128-bit authentication tag
   - CEK wrapped with RSA-OAEP-SHA256 using the configured RSA-3072/4096 public key
4. Each record is written as one JSON line in `*.elog.jsonl`.
5. `EncryptedAuditLoggerService` uses a background queue, daily/size rotation, retention, and fault isolation. A logging failure never crashes a business operation.
6. `EncryptedLogProvider` forwards `Microsoft.Extensions.Logging` `ILogger` calls into the same encrypted store.

## Outer envelope / پاکت بیرونی

Unauthenticated readers of `.elog.jsonl` see only:

| Field | Meaning |
|---|---|
| `v` | schema version |
| `keyId` | SHA-256 thumbprint of the SubjectPublicKeyInfo (supports key rotation) |
| `bucket` | UTC date bucket |
| `seq` | sequence number |
| `cek` / `nonce` / `tag` / `ct` | Base64 wrapped CEK, nonce, tag, ciphertext |

The outer envelope does **not** contain usernames, names, entity ids, PII, stack traces, or plaintext messages.

اگر کسی فایل‌های `.elog.jsonl` را روی دیسک بخواند، بدون کلید خصوصی آفلاین هیچ دادهٔ حساسی به دست نمی‌آورد.

## Tamper guarantee / تضمین دستکاری

AES-GCM authentication fails if ciphertext, tag, or nonce is altered. The offline decryptor reports tampered records and does not emit forged plaintext.

## No public key / نبود کلید عمومی

If no public key is configured, the status text is:

`لاگ رمزنگاری‌شده: کلید عمومی تنظیم نشده — غیرفعال`

Records are dropped or counted as dropped. The app **never** falls back to writing plaintext logs.

## Owner key setup / ساخت کلید مالک

Generate the key pair **outside the repository**:

```bash
dotnet run --project tools/HR.LogDecryptor -- keygen --out-dir "$HOME/hr-log-keys" --bits 4096
```

Optional passphrase-protected PKCS#8 private key:

```bash
dotnet run --project tools/HR.LogDecryptor -- keygen --out-dir "$HOME/hr-log-keys" --bits 4096 --passphrase-stdin
```

Store `private.pem` offline. Import only `public.pem` in **تنظیمات → لاگ رمزنگاری‌شده**. The UI rejects any PEM that contains `PRIVATE KEY`.

Verify a public key:

```bash
dotnet run --project tools/HR.LogDecryptor -- verify --public-key "$HOME/hr-log-keys/public.pem"
```

## Recovery / بازیابی و رمزگشایی

```bash
dotnet run --project tools/HR.LogDecryptor -- decrypt \
  --private-key "$HOME/hr-log-keys/private.pem" \
  --input "%LOCALAPPDATA%\HRSuite\encrypted-logs\records" \
  --output decrypted.jsonl
```

Filters:

```bash
--filter-category Auth.Login
--filter-level Error
```

On Linux the default log root is `~/.local/share/HRSuite/encrypted-logs` unless `HR_ENCRYPTED_LOGS` is set.

## In-app status / وضعیت داخل برنامه

Administrators can:

- paste/import `public.pem`
- see `keyId`, log folder, rotated file count/size, queued/written/dropped counters
- enable or disable logging
- write one synthetic encrypted health record

## What is logged / چه چیزی ثبت می‌شود

Startup/shutdown, unhandled exceptions, login/logout/access denials, and core mutations record **metadata, outcome, and latency**. API keys and full resume plaintext are not written.

## Tests / آزمون

Unit tests generate ephemeral RSA key pairs in memory. No real private key is stored in git, resources, config, or the WPF app.
