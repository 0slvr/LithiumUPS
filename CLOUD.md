# إعداد الوصول من خارج البيت (Firebase بحساب)

1. من console.firebase.google.com افتح المشروع.
2. Authentication ثم Sign-in method: فعّل Email/Password.
3. Project settings: انسخ Web API Key وضعه في `windows/CloudSync.cs` (ApiKey) وفي `android/.../Cloud.kt` (KEY) قبل البناء.
4. Realtime Database ثم Rules، الصق ثم Publish (القواعد القديمة تحت ups تنحذف):

```json
{
  "rules": {
    "users": {
      "$uid": {
        ".read": "auth != null && auth.uid === $uid",
        ".write": "auth != null && auth.uid === $uid",
        ".validate": "newData.isString() && newData.val().length < 1000"
      }
    }
  }
}
```

### حساب كوكل
- Firebase: فعّل Google في Sign-in method.
- Google Cloud Credentials: عميل Desktop (في `CloudSync.cs`)، وعميل Web (WEB_CLIENT_ID في `Cloud.kt`)، وعميل Android بالحزمة `app.lithiumups` وبصمة SHA-1 لمفتاح التوقيع.
- أسرار GitHub: `KEYSTORE_BASE64` و`KEYSTORE_PASSWORD`.

5. الحاسبة: صفحة PC، قسم Remote access: Create account.
6. الموبايل: Settings and control، قسم Remote access: Sign in بنفس الإيميل والباسورد.
- أسرار GitHub للحاسبة: `GOOGLE_PC_ID` و`GOOGLE_PC_SECRET` (لا تنكتب بالكود).
