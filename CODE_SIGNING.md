# Code signing policy / Політика підпису коду

Free code signing provided by [SignPath.io](https://about.signpath.io/), certificate by [SignPath Foundation](https://signpath.org/).

Безкоштовний підпис коду надає [SignPath.io](https://about.signpath.io/), сертифікат — [SignPath Foundation](https://signpath.org/).

## What is signed / Що підписується

Only `UaSwitch.exe` from the official release archive `UaSwitch-win.zip`, built from this repository by GitHub Actions ([`.github/workflows/build.yml`](.github/workflows/build.yml)) from a tagged commit (`v*`). Nothing built on a personal computer is signed.

Підписується лише `UaSwitch.exe` з офіційного архіву `UaSwitch-win.zip`, який GitHub Actions збирає з цього репозиторію з коміту з тегом `v*`. Нічого, зібраного на особистому комп'ютері, не підписується.

## Team roles / Ролі

| Role / Роль | Members / Учасники |
|---|---|
| Committers and reviewers / Автори й рецензенти | [Ruslan Pichkar](https://github.com/Ruslan-Pichkar) |
| Approvers / Затверджують підпис | [Ruslan Pichkar](https://github.com/Ruslan-Pichkar) |

External contributions come only through pull requests and are reviewed and merged by the maintainer. Part of the code is prepared with an AI coding assistant (Claude); every change goes through a pull request that the maintainer tests on Windows and merges himself. Every signing request is approved manually.

Зовнішні внески — лише через pull request, їх перевіряє й зливає мейнтейнер. Частину коду готує ШІ-асистент (Claude); кожна зміна йде через pull request, який мейнтейнер перевіряє на Windows і зливає сам. Кожен запит на підпис затверджується вручну.

All members use multi-factor authentication for GitHub and SignPath. / Усі учасники використовують двофакторну автентифікацію в GitHub і SignPath.

## Privacy policy / Конфіденційність

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.

The only network request UaSwitch makes is an update check — a single request to the public GitHub API (`api.github.com`, latest release info) — when the user clicks "Check for updates" or enables the daily check (off by default). It contains no user data; the program does not download or install anything by itself. Typed text, settings, statistics and word lists never leave the computer. "Report a problem" only opens a pre-filled GitHub issue page in the browser; the user decides whether to submit it.

Програма не передає жодної інформації іншим мережевим системам, якщо про це спеціально не попросить користувач чи людина, яка її встановлює або використовує. Єдиний мережевий запит — перевірка нової версії (публічний API GitHub), лише за кнопкою «Перевірити оновлення» або коли користувач сам увімкне щоденну перевірку (за замовчуванням вимкнена). Набраний текст, налаштування, статистика й списки слів не залишають комп'ютер. Докладніше: [uaswitch.github.io/UaSwitch/privacy.html](https://uaswitch.github.io/UaSwitch/privacy.html).

## System changes / Зміни в системі

UaSwitch does not install drivers or services and needs no administrator rights. It changes system settings only with the user's knowledge, as labeled in its settings window:

- "Start with Windows" — adds a `HKCU\...\Run` entry; removed when the option is turned off.
- "Don't show the Sticky Keys window after double Shift" — turns off the Sticky Keys hotkey prompt only while UaSwitch is running and restores the previous value on exit.

UaSwitch не встановлює драйверів чи служб і не потребує прав адміністратора. Системні параметри змінює лише відкрито, з підписом в налаштуваннях: автозапуск (запис у `HKCU\...\Run`, прибирається з вимкненням опції) і вікно «Залипання клавіш» (вимикається лише поки працює UaSwitch, після виходу повертається як було).
