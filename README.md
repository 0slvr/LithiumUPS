## LithiumUPS v1.0.0

أول إصدار منظم للمشروع على GitHub ويجمع نواتي Windows وAndroid مع النموذج الأولي لـ NUT[span_2](start_span)[span_2](end_span).

### أبرز ما يتضمنه الإصدار
- **Windows Client (`windows/`)**: مراقبة UPS وBMS عبر BLE، عميل NUT، تقدير SOC، سجل تفاصيل، وإعدادات متقدمة[span_3](start_span)[span_3](end_span).
- **Android Client (`android/`)**: قراءة BMS، خدمة تنبيهات خلفية، تشغيل بعد الإقلاع، سجل أحداث، وواجهات عرض (`BatteryView`, `BentoView`, `DetailsView`)[span_4](start_span)[span_4](end_span).
- **NUT Prototype (`prototype/nut_falcon.py`)**: أداة اختبار/ربط أولية[span_5](start_span)[span_5](end_span).
- **Workflows & Docs**: إضافة `.github/workflows/release.yml` وتنظيم ملفات التوثيق (`CHANGELOG.md`, `CLOUD.md`, `DEVICES-PLAN.md`)[span_6](start_span)[span_6](end_span).

### الملفات المرفقة (Assets)
- `LithiumUPS-Windows-x64-v1.0.0.zip` (أو المنفذ/الحزمة الناتجة من البناء)
- `LithiumUPS-Android-v1.0.0.apk` (يفضل توقيعه بنسخة Release)

### ملاحظات معروفة
- تحقق من إعدادات `release.yml` قبل الاعتماد الكامل على الرفع التلقائي للملفات.
- يوصى بمراجعة `CHANGELOG.md` للتفاصيل الدقيقة لكل وحدة.
