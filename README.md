# Website and App Blocker

[![License](https://img.shields.io/github/license/MohammedTsmu/WebsiteAndAppBlocker)](LICENSE.txt)
[![Issues](https://img.shields.io/github/issues/MohammedTsmu/WebsiteAndAppBlocker)](https://github.com/MohammedTsmu/WebsiteAndAppBlocker/issues)

Put distracting websites and apps in a locker while you study or work. Free, open source, for Windows 10 (1809 or later) and Windows 11, 64-bit. In English and Arabic.

[العربية](#بالعربية)

![Lockers shut during a session](screenshots/en-running.png)

## What it does

- **A pause before opening**: an app you choose asks why first. Ten seconds, one reason, then it opens for ten minutes, or you close it yourself. Only outside a lock.
- **Your own plan**: write "if I open YouTube while studying, then I walk for five minutes" once, and see it at the moment you need it.
- **Loosening starts tomorrow**: tightening is immediate. Raising a limit, removing something, or clearing the schedule waits for the next day, so the moment of temptation does not decide. You have ten minutes to undo a slip, and you can turn this off.
- **A weekly review**: "27 of the last 30 days", the hours you try most, and one suggestion a week. One bad day never sets the count back to zero.
- **Lock once, or in rounds**: focus, rest, focus. The lockers open for each rest and shut again by themselves.
- **Daily limits for apps**: after its time is used up, an app stays closed until midnight, lock or no lock.
- **Weekly schedule**: paint the hours you want locked on each day.
- **Websites and apps together**, with ready-made groups for social media, video, games, and chat.
- **Time to save**: an open app gets 30 seconds before it closes.
- **Early unlock without puzzles**: ask, wait (ten minutes, or your own choice up to 30), then type a sentence that stays on screen.
- **One short break** in a single lock.
- **Strict mode**: during a lock you can tighten the rules, but not loosen them.
- **Stands up to a VPN or proxy** in Chrome and Edge, if you turn on blocking inside the browser.
- **Five short sounds**, for a lock, its end, a rest, the pause and a notice. A try to open a locked app stays silent. You can turn them off.
- **Settings for all of it**, each with sensible bounds.
- **Optional password** with a recovery code.
- **History** of locked time and tries to open blocked apps. It stays on your computer.
- **Clean uninstall**: every website block is removed with the program.

| Schedule and settings | List and early unlock |
|---|---|
| ![Weekly schedule](screenshots/en-week.png) | ![List](screenshots/en-list.png) |
| ![A pause before opening](screenshots/en-ask.png) | ![The week in review](screenshots/en-log.png) |
| ![My plan](screenshots/en-plan.png) | ![Settings](screenshots/en-settings.png) |

## Install

1. Download the setup file from [Releases](https://github.com/MohammedTsmu/WebsiteAndAppBlocker/releases).
2. Run it. Windows asks for administrator permission once, to install the blocking service.

The setup file is not signed with a paid certificate, so Windows SmartScreen may show a warning. Compare the file's SHA-256 with the one on the release page.

Some Windows 11 computers have Smart App Control turned on. It can block unsigned programs, sometimes only after they were installed. If it blocks this one, the blocker will not work reliably on that computer until the program is signed. Turning off a Windows protection for it is not worth it.

If version 1 is installed, setup offers to remove it and keeps your lists.

## Good to know

- Websites are blocked through the Windows `hosts` file, one domain and its `www` address at a time. A VPN, a proxy, or a browser with its own DNS can go around that.
- **Block inside the browser** in the settings closes that gap in Chrome and Edge. It uses the browser's own policy list and leaves entries from others alone. A browser reads the list when it starts, so reopen it after a lock starts, and again if a site is still blocked in a rest or after the lock. While a lock runs, the browser says it is managed. Firefox is not covered.
- **Close VPN programs** ends well-known VPN apps during a lock. A VPN that runs as a Windows service or as a browser extension stays on, and the program cannot see an extension.
- When two rules meet, the stricter one wins: a scheduled hour outranks a rest, and a used-up daily limit outranks both. The pause comes last.
- Daily limits count the app you are using. If you close the program's window from the tray, they count all the time the app is open.
- Blocking a browser as an app blocks everything in it.
- In strict mode the program cannot be uninstalled during a lock. Open the lock first: wait, then type the sentence. If the blocking service is not running, uninstalling always works, so you are never stuck.
- Someone with administrator rights can still get around everything. The program helps you keep a promise to yourself. It is not a parental control system.
- What it does not stop: a renamed program without any version details, Firefox and Brave with their own DNS or a VPN, and Windows safe mode.
- Moving the clock or the time zone does not end a lock or empty a daily limit. A new time zone counts from the next day. An administrator who stops the service, moves the clock and restarts the computer can still shorten a lock.
- The first password needs a Windows administrator, so another user of the computer cannot lock you out of the settings.
- The pause needs the program's window, which may stay hidden next to the clock. If you close it from there, apps open without a question. Locks, the schedule and daily limits go on either way.
- Everything you answer stays on your computer. If it feels bigger than a tool can handle, talking to a specialist is a good step.
- If a website stays blocked after a lock ends, open **Settings** and choose **Repair connection**.

## Build

Needs the .NET 11 SDK and [Inno Setup 6](https://jrsoftware.org/isinfo.php).

```powershell
dotnet test tests/Locker.Core.Tests
powershell -ExecutionPolicy Bypass -File installer/build.ps1
```

To look at the window without installing or blocking anything:

```powershell
dotnet run --project src/Locker.App -- --demo
```

`tests/sandbox/run.ps1` installs, uses, and uninstalls the real program inside Windows Sandbox, so your own computer is not changed.

| Folder | Contents |
|---|---|
| `src/Locker.Core` | Rules, storage, hosts file. No Windows calls. |
| `src/Locker.Service` | Windows service that does the blocking |
| `src/Locker.App` | The window. Runs without administrator rights. |
| `installer` | Setup |
| `tests` | Unit tests, offscreen screenshots, sandbox test |

## License

[AGPL-3.0](LICENSE.txt). Third-party notices are in [THIRD-PARTY.txt](THIRD-PARTY.txt).

---

<div dir="rtl">

## بالعربية

ضع المواقع والتطبيقات التي تشتتك في خزانة مقفلة وقت الدراسة أو العمل. البرنامج مجاني ومفتوح المصدر، ويعمل على Windows 10 (الإصدار 1809 فأحدث) وWindows 11.

![الخزائن مقفلة أثناء الجلسة](screenshots/ar-running.png)

![وقفة قبل الفتح](screenshots/ar-ask.png)

![مراجعة الأسبوع](screenshots/ar-log.png)

![الإعدادات](screenshots/ar-settings.png)

- **وقفة قبل الفتح**: التطبيق الذي تختاره يسألك لماذا أولًا. عشر ثوانٍ وسبب واحد، ثم يُفتح عشر دقائق، أو تغلقه بنفسك. تعمل خارج القفل فقط.
- **خطتك أنت**: اكتب «إذا فتحت YouTube وأنا أدرس، فسوف أمشي خمس دقائق» مرة واحدة، وتراها لحظة الحاجة.
- **التخفيف يبدأ غدًا**: التشديد فوري. رفع الحد أو الحذف أو مسح الجدول ينتظر اليوم التالي. لك عشر دقائق للتراجع عن الخطأ، وتستطيع إيقاف هذه القاعدة.
- **مراجعة أسبوعية**: «التزمت 27 يومًا من آخر 30»، والساعات التي تكثر فيها محاولاتك، واقتراح واحد في الأسبوع. يوم سيئ لا يعيد العد إلى الصفر.
- **قفل مرة واحدة أو في دورات**: تركيز ثم راحة ثم تركيز. تُفتح الخزائن في كل راحة وتُقفل وحدها بعدها.
- **حد يومي للتطبيقات**: إذا انتهى وقت التطبيق بقي مغلقًا حتى منتصف الليل، بقفل أو بدونه.
- **جدول أسبوعي**: لوّن الساعات التي تريد القفل فيها.
- **مواقع وتطبيقات معًا**، مع مجموعات جاهزة للتواصل والفيديو والألعاب والمحادثة.
- **وقت للحفظ**: 30 ثانية قبل إغلاق التطبيق المفتوح.
- **فتح مبكر بلا ألغاز**: اطلب المفتاح، وانتظر عشر دقائق (أو المدة التي تختارها حتى 30)، ثم اكتب جملة ظاهرة أمامك.
- **استراحة قصيرة واحدة** في القفل الواحد.
- **وضع صارم**: أثناء القفل تشدّد القواعد ولا تخفّفها.
- **يقاوم الـVPN والبروكسي** في Chrome وEdge إذا فعّلت «حجب داخل المتصفح». أعد فتح المتصفح بعد بدء القفل، وبعد انتهائه إن بقي موقع محجوبًا. لا يشمل Firefox، ولا يرى البرنامج إضافات الـVPN داخل المتصفح.
- **خمسة أصوات قصيرة** للقفل وانتهائه والراحة والوقفة والتنبيه. محاولة فتح تطبيق مقفل تبقى صامتة، وتستطيع إيقاف الأصوات.
- **إعدادات لكل ذلك**، ولكل إعداد حدود واضحة.
- **كلمة مرور اختيارية** مع رمز استرداد.
- **سجل** يبقى على جهازك فقط.
- **إزالة نظيفة**: يُرفع حجب كل المواقع عند إزالة البرنامج.

إذا التقت قاعدتان فازت الأشد: ساعة الجدول أقوى من الراحة، والحد اليومي المنتهي أقوى منهما. والوقفة أضعفها.

في الوضع الصارم لا يُزال البرنامج أثناء القفل: افتح القفل أولًا بالانتظار ثم الجملة. وإذا كانت خدمة الحجب متوقفة فالإزالة ممكنة دائمًا، فلا يعلق أحد. من يملك صلاحية المسؤول يستطيع تجاوز كل شيء، فالبرنامج يعينك على وعد لنفسك وليس رقابة أبوية.

تحتاج الوقفة إلى أن تبقى نافذة البرنامج عاملة ولو مخفية بجانب الساعة. وإذا شعرت أن الأمر أكبر من أداة، فالحديث مع مختص خطوة جيدة.

حمّل ملف التثبيت من [صفحة الإصدارات](https://github.com/MohammedTsmu/WebsiteAndAppBlocker/releases) وشغّله.

الملف غير موقّع بشهادة مدفوعة، فقد يعرض Windows SmartScreen تحذيرًا. قارن بصمة SHA-256 بالمكتوبة في صفحة الإصدار. وفي بعض أجهزة Windows 11 تعمل حماية Smart App Control، وقد تمنع البرامج غير الموقّعة ولو بعد تثبيتها. إن منعت هذا البرنامج فلن يعمل بثبات على ذلك الجهاز إلى أن يُوقّع، ولا ننصح بإيقاف حماية ويندوز لأجله.

</div>
