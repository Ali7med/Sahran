# سهران · Sahran

<div dir="rtl">

يُبقي حاسوب Windows مستيقظاً للمدة التي تحددها. تطبيق WPF بواجهة عربية بتصميم زجاجي.

</div>

Keep your Windows PC awake on a timer, with separate sleep and hibernate guards, shutdown blocking, and a screen blackout that doesn't put the PC to sleep. An Arabic (RTL) glass-style WPF app.

<p align="center">
  <img src="docs/screenshot.png" alt="Sahran main window" width="360">
</p>

---

<div dir="rtl">

## المزايا

- **مؤقت:** مدد جاهزة (15 دقيقة حتى 8 ساعات أو بلا حد)، أو تكتب مدة (`1:30` أو `90` أو `1.5`) أو ساعة انتهاء (`11:30 م` أو `23:30`). تمديد 15 دقيقة بضغطة.
- **حماية منفصلة، كل واحدة بمفتاح:**
  - منع السكون
  - منع السبات (Hibernate)
  - إبقاء الشاشة مضاءة
  - حجب الإطفاء وإعادة التشغيل
  - تجاهل غطاء اللابتوب وأزرار الطاقة
- **عند انتهاء المدة:** لا شيء، أو سكون، أو سبات، أو إطفاء، أو إعادة تشغيل. قبل التنفيذ بدقيقة ينذرك التطبيق وتگدر تلغي أو تمدد.
- **إطفاء الشاشة الآن:** يعتّم الشاشة ويبقي الحاسوب شغالاً (التفاصيل أدناه).
- **أيقونة بجانب الساعة** بقائمة زجاجية: الحالة، بدء وإيقاف السهر، إطفاء الشاشة، فتح النافذة، إغلاق.
- **نافذة واحدة فقط:** تشغيل ثانٍ يُظهر النافذة المفتوحة.

## كيف يعمل

| الميزة | الطريقة |
| --- | --- |
| منع السكون وإبقاء الشاشة | `SetThreadExecutionState` مع طلب طاقة باسم (`PowerCreateRequest`) يظهر في `powercfg /requests` |
| منع السبات | يضبط "Hibernate after" في خطة الطاقة على "Never" طوال السهر |
| تجاهل الغطاء والأزرار | يضبط إجراءات الغطاء وزر الطاقة وزر السكون على "لا شيء" في خطة الطاقة |
| حجب الإطفاء | `ShutdownBlockReasonCreate` مع رفض `WM_QUERYENDSESSION` |
| إطفاء الشاشة | انظر القسم التالي |

أي تعديل على خطة الطاقة يُحفظ أصله في `%LOCALAPPDATA%\Sahran\` قبل التغيير، ويُرجَّع عند الإيقاف أو الخروج، وعند التشغيل التالي إذا أُغلق التطبيق فجأة.

## إطفاء الشاشة على أجهزة Modern Standby

على لابتوبات Modern Standby (S0 low power idle) إطفاء الشاشة نفسه هو الدخول في السكون، ويسجله Windows بالحدث `Kernel-Power 506` والسبب `SC_MONITORPOWER`. لذلك لا يمكن لأي برنامج إطفاء الشاشة هناك بدون سكون.

يكتشف سهران هذه الأجهزة، ويستبدل الإطفاء بتعتيم: نافذة سوداء فوق كل شاشة، والسطوع إلى 0، مع إبقاء الجهاز مستيقظاً. أول حركة ماوس أو ضغطة مفتاح تُنهيه وتعيد السطوع الأصلي. على الأجهزة الأخرى يُستعمل إطفاء الشاشة الحقيقي.

التعتيم لا يُطفئ لوحة العرض فعلياً. يوفّر معظم طاقة الإضاءة الخلفية وليس كلها، وعلى الشاشات الخارجية يخفي المحتوى فقط.

## حدود لا يستطيع أي تطبيق تجاوزها

- السكون أو السبات الذي تطلبه بنفسك من قائمة ابدأ لا يمكن منعه.
- الإطفاء العادي يظهر معه تأكيد من Windows وخيار "إيقاف التشغيل على أي حال". الإطفاء الإجباري (تحديثات إجبارية، ضغطة طويلة على زر الطاقة) لا يُحجب.
- تعديل أزرار الطاقة والسبات قد يحتاج صلاحيات مسؤول على بعض الأجهزة. إذا رفض Windows يرجع المفتاح إلى الإيقاف ويكتب التطبيق السبب.

## البناء والتشغيل

المتطلبات: Windows 10 أو 11 (الزجاج الكامل يحتاج Windows 11 إصدار 22H2 أو أحدث) و[.NET 10 SDK](https://dotnet.microsoft.com/download).

</div>

```bash
# تشغيل
dotnet run --project Sahran.csproj -c Release

# ملف exe واحد لا يحتاج تنصيب .NET
dotnet publish Sahran.csproj -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:EnableCompressionInSingleFile=true -p:DebugType=none -o dist/Sahran
```

<div dir="rtl">

> الملف غير موقّع. على الأجهزة المفعّل عليها **Smart App Control** قد يُمنع التشغيل، والحل الدائم هو التوقيع بشهادة Code Signing. وقد تظهر شاشة SmartScreen ("Windows protected your PC") عند أول تشغيل.

## الملفات والبيانات

- الإعدادات: `%LOCALAPPDATA%\Sahran\settings.json`
- نسخ احتياطية مؤقتة لإعدادات الطاقة (تُحذف بعد الإرجاع): `power-buttons.json` و`power-hibernate.json` و`power-brightness.json`

## هيكل الكود

| المسار | المحتوى |
| --- | --- |
| `MainWindow.xaml(.cs)` | النافذة الرئيسية والمؤقت وربط الحماية |
| `TrayMenu.xaml(.cs)` | قائمة الأيقونة |
| `Services/PowerGuard.cs` | طلبات الطاقة لمنع السكون والشاشة |
| `Services/PowerPlanOverride.cs` | تعديل خطة الطاقة مؤقتاً مع حفظ الأصل وإرجاعه |
| `Services/ScreenBlackout.cs` | تعتيم الشاشة وخفض السطوع |
| `Services/DisplayPower.cs` | إطفاء الشاشة الحقيقي واكتشاف Modern Standby |
| `Services/EndAction.cs` | إجراء نهاية المدة |
| `Services/TimeInput.cs` | قراءة المدة وساعة الانتهاء المكتوبة |
| `Controls/AirLayer.cs` | الهواء المتحرك بالخلفية |
| `Controls/FocusVisual.cs` | إظهار علامة التركيز مع الكيبورد فقط |
| `Native/` | استدعاءات Win32 وخلفية Acrylic |

</div>
