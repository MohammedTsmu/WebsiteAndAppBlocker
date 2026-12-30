# Website and App Blocker

[![License](https://img.shields.io/github/license/MohammedTsmu/WebsiteAndAppBlocker)](LICENSE.txt)
[![Issues](https://img.shields.io/github/issues/MohammedTsmu/WebsiteAndAppBlocker)](https://github.com/MohammedTsmu/WebsiteAndAppBlocker/issues)

Put distracting websites and apps in a locker while you study or work. Free, open source, for Windows 10 (1809 or later) and Windows 11, 64-bit. In English and Arabic.

[العربية](#بالعربية)

![Lockers shut during a session](screenshots/en-running.png)

## What it does

- **Lock once, or in rounds**: focus, rest, focus. The lockers open for each rest and shut again by themselves.
- **Daily limits for apps**: after its time is used up, an app stays closed until midnight, lock or no lock.
- **Weekly schedule**: paint the hours you want locked on each day.
- **Websites and apps together**, with ready-made groups for social media, video, games, and chat.
- **Time to save**: an open app gets 30 seconds before it closes.
- **Early unlock without puzzles**: ask, wait (ten minutes, or your own choice up to 30), then type a sentence that stays on screen.
- **One short break** in a single lock.
- **Strict mode**: during a lock you can tighten the rules, but not loosen them.
- **Stands up to a VPN or proxy** in Chrome and Edge, if you turn on blocking inside the browser.
- **Settings for all of it**, each with sensible bounds.
- **Optional password** with a recovery code.
- **History** of locked time and tries to open blocked apps. It stays on your computer.
- **Clean uninstall**: every website block is removed with the program.

| Schedule and settings | List and early unlock |
|---|---|
| ![Weekly schedule](screenshots/en-week.png) | ![List](screenshots/en-list.png) |
| ![Settings](screenshots/en-settings.png) | ![Early unlock](screenshots/en-unlock.png) |

## Install

1. Download the setup file from [Releases](https://github.com/MohammedTsmu/WebsiteAndAppBlocker/releases).
2. Run it. Windows asks for administrator permission once, to install the blocking service.

The setup file is not signed with a paid certificate, so Windows SmartScreen may show a warning. Compare the file's SHA-256 with the one on the release page.

If version 1 is installed, setup offers to remove it and keeps your lists.

## Good to know

- Websites are blocked through the Windows `hosts` file, one domain and its `www` address at a time. A VPN, a proxy, or a browser with its own DNS can go around that.
- **Block inside the browser** in the settings closes that gap in Chrome and Edge. It uses the browser's own policy list and leaves entries from others alone. A browser reads the list when it starts, so reopen it after a lock starts, and again if a site is still blocked in a rest or after the lock. While a lock runs, the browser says it is managed. Firefox is not covered.
- **Close VPN programs** ends well-known VPN apps during a lock. A VPN that runs as a Windows service or as a browser extension stays on, and the program cannot see an extension.
- When two rules meet, the stricter one wins: a scheduled hour outranks a rest, and a used-up daily limit outranks both.
- Daily limits count the app you are using. If you close the program's window from the tray, they count all the time the app is open.
- Blocking a browser as an app blocks everything in it.
- Someone with administrator rights can always uninstall the program. It helps you keep a promise to yourself. It is not a parental control system.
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

![الإعدادات](screenshots/ar-settings.png)

- **قفل مرة واحدة أو في دورات**: تركيز ثم راحة ثم تركيز. تُفتح الخزائن في كل راحة وتُقفل وحدها بعدها.
- **حد يومي للتطبيقات**: إذا انتهى وقت التطبيق بقي مغلقًا حتى منتصف الليل، بقفل أو بدونه.
- **جدول أسبوعي**: لوّن الساعات التي تريد القفل فيها.
- **مواقع وتطبيقات معًا**، مع مجموعات جاهزة للتواصل والفيديو والألعاب والمحادثة.
- **وقت للحفظ**: 30 ثانية قبل إغلاق التطبيق المفتوح.
- **فتح مبكر بلا ألغاز**: اطلب المفتاح، وانتظر عشر دقائق (أو المدة التي تختارها حتى 30)، ثم اكتب جملة ظاهرة أمامك.
- **استراحة قصيرة واحدة** في القفل الواحد.
- **وضع صارم**: أثناء القفل تشدّد القواعد ولا تخفّفها.
- **يقاوم الـVPN والبروكسي** في Chrome وEdge إذا فعّلت «حجب داخل المتصفح». أعد فتح المتصفح بعد بدء القفل، وبعد انتهائه إن بقي موقع محجوبًا. لا يشمل Firefox، ولا يرى البرنامج إضافات الـVPN داخل المتصفح.
- **إعدادات لكل ذلك**، ولكل إعداد حدود واضحة.
- **كلمة مرور اختيارية** مع رمز استرداد.
- **سجل** يبقى على جهازك فقط.
- **إزالة نظيفة**: يُرفع حجب كل المواقع عند إزالة البرنامج.

إذا التقت قاعدتان فازت الأشد: ساعة الجدول أقوى من الراحة، والحد اليومي المنتهي أقوى منهما.

حمّل ملف التثبيت من [صفحة الإصدارات](https://github.com/MohammedTsmu/WebsiteAndAppBlocker/releases) وشغّله.

</div>
