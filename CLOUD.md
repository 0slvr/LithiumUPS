# إعداد الوصول من خارج البيت

## Firebase (الأساسي)
1. من console.firebase.google.com: أنشئ مشروعاً ثم Realtime Database.
2. تبويب Rules، الصق ثم Publish:

```json
{
  "rules": {
    "ups": {
      "$k": {
        ".read": "$k.length >= 32",
        ".write": "$k.length >= 32",
        ".validate": "newData.isString() && newData.val().length < 1000"
      }
    }
  }
}
```

3. انسخ رابط القاعدة (https://...firebaseio.com أو ...firebasedatabase.app).

## Supabase (الاحتياطي)
1. من supabase.com: أنشئ مشروعاً، وفي SQL Editor نفّذ:

```sql
create table public.ups (k text primary key, d text not null);
alter table public.ups enable row level security;
revoke all on public.ups from anon, authenticated;

create function public.set_ups(p_k text, p_d text) returns void
language sql security definer set search_path = public as $$
  insert into ups select p_k, p_d where length(p_k) >= 32 and length(p_d) < 1000
  on conflict (k) do update set d = excluded.d
$$;

create function public.get_ups(p_k text) returns text
language sql security definer stable set search_path = public as $$
  select d from ups where k = p_k
$$;

grant execute on function public.set_ups(text, text), public.get_ups(text) to anon;
```

2. انسخ Project URL ومفتاح publishable (أو anon). لا تستعمل service_role أبداً.

## لكل المستخدمين
ضع الروابط والمفتاح العام في `windows/CloudSync.cs` (ثوابت Default) قبل البناء. المستخدم يشغّل "المتابعة من خارج البيت" فقط، ويترك الخانات فارغة.

## البرنامج
1. الحاسبة: صفحة PC، قسم Remote access: الصق رابط Firebase ورابط Supabase ومفتاحه ثم Save.
2. الموبايل داخل البيت: اكتب الـPIN وافتح التطبيق وهو متصل بالحاسبة؛ ينسخ الإعدادات تلقائياً.
3. اطفئ الـWiFi وافتح التطبيق: يظهر سطر Cloud.
