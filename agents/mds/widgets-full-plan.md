# خطة Widgets الكاملة متعددة المنصات

## قاعدة الحالة

الحالات المسموحة هي **لم تتم الإضافة** و**قيد التنفيذ** و**تمت الإضافة**. تعني **قيد التنفيذ** أن هناك تنفيذاً فعلياً قابلاً للبناء أو الاختبار لكن بوابات القبول المطلوبة لم تكتمل بعد. لا تتغير أي حالة إلى **تمت الإضافة** إلا بعد نجاح البناء والتثبيت والقبول الحقيقي على المنصة، ولا تظهر ميزة غير مكتملة في Production.

| المكوّن | الحالة |
| --- | --- |
| Core والعقود المشتركة | قيد التنفيذ |
| محرر React والمعاينة | قيد التنفيذ |
| Android Home/Lock Screen | قيد التنفيذ |
| iOS/iPadOS WidgetKit | قيد التنفيذ |
| Windows 11 System Widget | قيد التنفيذ |
| Windows 10/11 Companion | قيد التنفيذ |
| القالب العام | تمت الإضافة |

## سجل التنفيذ المثبت حتى الآن

- Core: العقود، Profiles الذرية، revision، CRUD/RPC، Projection، RenderTree، resolver، الخصوصية، منع overflow الصامت، Android capabilities، Windows Adaptive Cards وprojection store وإعدادات Companion الذرية موجودة. آخر تشغيل محلي: **277/277** اختبار .NET ناجح. الحالة **قيد التنفيذ** إلى أن تكتمل بوابات المنصات المستهلكة لها.
- React: المحرر والمعاينة من RenderTree التابعة لـCore موجودان خلف `VITE_WIDGET_DEVELOPMENT=true` فقط، وأضيفت شاشة Companion وإعدادات profile والحجم والتشغيل مع Windows. السيناريو `12-widget-editor` نجح بـ19 assertion وصفر warnings، وكل RPC المقاسة أقل من 300ms. في 2026-08-28 نجح typecheck وفحص المعمارية وبناء الويب وبناء الهاتف واختبار الشبكة المتدهورة. لا يظهر المحرر في Production، والحالة **قيد التنفيذ** حتى قبول المنصات ولقطات المصفوفة كاملة.
- Android: RemoteViews وChronometer وresolver للحجم/Keyguard والترحيل والسجلات موجودة. Receivers معطلة في البناء العادي، ولا تُفعّل إلا مع `WidgetDevelopment=true`. نجح بناء Android Debug مع Widgets والبناء العادي كلاهما بلا أخطاء أو تحذيرات في 2026-08-28. لا يوجد جهاز ADB موصول لإجراء تثبيت وقبول Home/Keyguard الحقيقي، لذلك الحالة **قيد التنفيذ**.
- Windows 11: Provider معزول يبنى Debug/Release بلا تحذيرات، ويسجل instances ويرتبط بملف Profiles، والتطبيق ينشر RenderTrees للأحجام small/medium/large. لم تُنشأ بعد الحزمة MSIX الموقعة الواحدة ولم ينجح install/upgrade أو Widgets Board UI Automation؛ الحالة **قيد التنفيذ**.
- iOS: مصدر WidgetKit المعزول موجود ولا يدخل Production. لا يوجد قبول Mac/iPhone، لذلك الحالة **قيد التنفيذ**.
- Windows Companion: نافذة React ثانية داخل نفس العملية موجودة خلف `WidgetDevelopment=true`، بلا إطار نظام وقابلة للحجم الدلالي والسحب والإغلاق من HTML، مع حفظ profile والحجم والموقع والتشغيل الاختياري مع Windows. أصبح `WidgetDevelopment=true` افتراضياً لكل بناء Debug كي يظهر المحرر عند F5 من Visual Studio، بينما يبقى Release مغلقاً افتراضياً. أُلغي إعادة استخدام web assets بين أوضاع البناء المختلفة، وصار كل build يعيد توليد الواجهة المضمّنة بوضعه الصحيح. نجح بناء Windows التجريبي والعادي بلا أخطاء أو تحذيرات، وشُغلت صفحة Widgets فعلياً على Windows 11 وعُرضت Projection من Core، وأظهرت الصفحة شجرة Accessibility ممتلئة. الحالة **قيد التنفيذ** لأن اختبار Windows 10 وDPI وmulti-monitor وتفاعل السحب/الإغلاق الكامل لم يكتمل بعد.
- القالب: `widgetSupport=none|cross-platform` وافتراضه `none`. أضيفت عقود Renderer/host notifier وترحيل Profiles وinstance assignments. في 2026-08-28 تم إنشاء `FutureWidgetApp` جديد من القالب وتشغيل **5/5** اختبارات Release، وإنشاء وبناء `PlainFutureApp` الافتراضي بلا ملفات Widgets، وفحص المشروعين بلا أي اسم PrayAdFree. الحالة **تمت الإضافة**.

## المصدر المشترك

- `PrayAdFree.Core` هو المصدر الوحيد للحسابات والبيانات وقواعد اختيار المحتوى.
- يضاف `WidgetProfile` مستقل مع الاسم، القالب، revision، الكثافة الدلالية، ترتيب عناصر Projection، حجم الخط الدلالي، الألوان، الشفافية، الثيم والخصوصية.
- يضاف `WidgetHostCapabilities` لوصف المنصة والسطح والعائلة والمساحة وعدد العناصر والأفعال المدعومة.
- يضاف `WidgetProjection` للبيانات المحسوبة و`WidgetRenderTree` للنصوص والصفوف والتقدم والأفعال وAccessibility.
- `WidgetLayoutResolver` وحده يقرر ما يظهر حسب Profile وإمكانات المضيف. Renderers لا تحسب الصلاة ولا تختار المحتوى.
- تحفظ Profiles وارتباطات instances ذرياً، مع ترحيل Widgets الحالية وحفظ حالة التسبيح.
- تضاف RPCs: catalog، profiles، create، patch، duplicate، delete، preview، installed instances وassign profile. كل mutation يعيد الحالة المؤكدة كاملة، وكل RPC محلي دون 300ms وبلا read لاحق أو طلب مكرر.

## القوالب والمحرر

القوالب الأساسية: الصلاة القادمة، جدول اليوم، الصيام، التسبيح، التاريخ والصلاة، وزاوية القبلة الثابتة. يمكن إنشاء ونسخ وتسمية وتعديل وحذف Profile وربطها بكل instance.

محرر React يعرض Preview حي من `WidgetRenderTree` نفسها لمنصات Android وiPhone وWindows، ويمنع الحفظ عند overflow أو contrast غير صالح. المستخدم يختار Dimension دلالية وProjection ولا يدخل Pixels. لا تتحول Widget إلى صورة؛ النصوص والأفعال تبقى أصلية وقابلة للوصول.

## المنصات

- Android يبقي `RemoteViews` كـrenderer رفيع، يقرأ الحجم والـhost category الفعليين، ويدعم Home وKeyguard حيث يدعم الجهاز ذلك. إلى أن ينجح القبول الحقيقي، تبنى receivers معطلة افتراضياً ولا تُفعّل إلا ببناء `WidgetDevelopment=true`؛ لذلك لا تظهر ميزة ناقصة في Production.
- iOS يضيف WidgetKit Extension وApp Group وAppIntent لاختيار Profile، مع عائلات accessory وsystem وAlways-On وRTL وDynamic Type.
- Windows 11 ينتقل إلى حزمة MSIX واحدة تضم التطبيق وWidget Provider عالمي Offline مبني على Adaptive Cards، مع ترحيل بيانات النسخة unpackaged.
- Windows 10/11 Companion نافذة React ثانية داخل التطبيق نفسه، بلا إطار أو أزرار نظام، حجمها من الإعدادات وموقعها بالسحب. زر X يغلق النافذة فقط، والتشغيل مع Windows اختياري ومغلق افتراضياً.
- القالب العام يحصل على العقود والمعاينة ونقاط امتداد Renderers وخيار `widgetSupport=none|cross-platform` وافتراضه `none`.

## الأخطاء والتحديث

- لا fallback لموقع أو طريقة حساب أو أوقات مختلقة. نقص البيانات يظهر خطأ واضحاً وآخر وقت تحديث.
- تغير الموقع والحساب واللغة والثيم والمنطقة الزمنية وحدود الصلاة يولد Projection واحدة ثم يحدث instances.
- الأخطاء تسجل المنصة وinstance/profile والحجم/revision ومدة Projection والرندرة في ملف.
- شاشة القفل تخفي الموقع التفصيلي افتراضياً.

## الاختبارات والقبول

- Core: كل قالب وحجم ولغة و12/24 ساعة ومنتصف الليل وبعد العشاء والمنطقة الزمنية والمواقع القطبية ونقص البيانات، إضافة إلى property/migration/RPC/performance tests.
- React: كل control وقيم قبل/بعد وCRUD والربط، screenshots لكل منصة وحجم ولغة وثيم وخط، overflow وcontrast وRTL وkeyboard وAccessibility.
- Android: size/capability tests، محاكيات قديم/حديث، جهاز Samsung حقيقي، Home/Keyguard، resize/restart/locale/location/update، screenshots وAccessibility.
- iOS: XCTest وsnapshots لكل family، ثم Release على Mac وتثبيت تحديث واختبار قفل وشاشة رئيسية على iPhone حقيقي. أثناء التنفيذ تبقى **قيد التنفيذ**، ولا تصبح **تمت الإضافة** قبل ذلك.
- Windows: Adaptive Card tests، MSIX install/upgrade/migration، Windows 11 UI Automation، وCompanion على Windows 10/11 وDPI وmulti-monitor.
- لكل منصة وقالب تقرير تحت `agents/mds/widget-acceptance/` بعناوين `##input`, `##Actions`, `##Tested`, `##Faild+why`, `##things to fix`, `##remarks`.
- أي فشل أو BLOCKED يمنع حالة **تمت الإضافة**؛ يبقى المكوّن الذي بدأ تنفيذه **قيد التنفيذ**. لا Release قبل صفر أخطاء وoverflow وmixed language وفقد بيانات، وكل العمليات المحلية دون 300ms.

- 2026-12-04: بقرار المستخدم صار `WidgetDevelopment=true` افتراضياً في كل بناء (Release أيضاً)، ومحرر الويدجت ظاهر في التطبيقات المثبتة ومخفي في موقع الويب فقط. للبناء بدون ويدجت: `-p:WidgetDevelopment=false`. تحذير: تثبيت APK بلا ويدجت يعطّل الـreceivers فيحذف Android الويدجتات الموضوعة.
