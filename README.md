<p align="center"><img src="docs/brand/logo.svg" alt="Tropa" width="128" height="128"></p>

# Tropa — клиент для подключения к собственным серверам на базе v2rayN

**Tropa** («Тропа») подключает компьютер к вашему собственному серверу Xray или sing-box.
Так можно пользоваться зарубежными сервисами, которые ограничивают доступ из России
из-за санкций, а также защищать соединение в общественных сетях и работать с домашними
и рабочими ресурсами. Российские сайты при этом открываются напрямую, без сервера.

Это форк [v2rayN](https://github.com/2dust/v2rayN)
для русскоязычных пользователей: настольный клиент для Windows, Linux и macOS на ядрах
[Xray](https://github.com/XTLS/Xray-core) и [sing-box](https://github.com/SagerNet/sing-box).

- [Скачать Tropa для компьютера](https://github.com/johndoecesko/TROPA/releases/latest). Для Windows x64 с главным экраном Zen выберите архив `Tropa-windows-64-desktop.zip`.
- [Что нового в Tropa 9.0 Preview для Windows x64](docs/tropa-9.md) и [инструкция по подключению](docs/connection-8.3.md).
- Фирменный стиль, цвета и значки: [docs/brand](docs/brand/README.md).
- Весь код и основная работа принадлежат авторам upstream-проекта
  [2dust/v2rayN](https://github.com/2dust/v2rayN) и участникам сообщества; лицензия сохранена (см. `LICENSE`).
  Ниже — оригинальное описание upstream.

---

# v2rayN

### A GUI client for Windows, Linux and macOS. Support [Xray](https://github.com/XTLS/Xray-core) and [sing-box](https://github.com/SagerNet/sing-box) and [others](https://github.com/2dust/v2rayN/wiki/List-of-supported-cores)

[![CodeFactor](https://www.codefactor.io/repository/github/2dust/v2rayn/badge)](https://www.codefactor.io/repository/github/2dust/v2rayn)
[![Release](https://img.shields.io/github/v/release/2dust/v2rayN?logo=github&label=Release)](https://github.com/2dust/v2rayN/releases)
[![Downloads](https://img.shields.io/github/downloads/2dust/v2rayN/latest/total?logo=github&label=Downloads)](https://github.com/2dust/v2rayN/releases)
[![Telegram](https://img.shields.io/badge/Telegram-Chat-26A5E4?logo=telegram)](https://t.me/v2rayn)
 
[![Windows](https://img.shields.io/badge/Windows-supported-0078D6?logo=windows)](https://github.com/2dust/v2rayN) 
[![Linux](https://img.shields.io/badge/Linux-supported-FCC624?logo=linux&logoColor=000)](https://github.com/2dust/v2rayN) 
[![macOS](https://img.shields.io/badge/macOS-supported-000000?logo=apple)](https://github.com/2dust/v2rayN) 
[![GPG Signed](https://img.shields.io/badge/GPG-signed-4B32C3?logo=gnuprivacyguard)](https://github.com/2dust/v2rayN)


---

## Download / 下载

Download the latest release here:

在这里下载最新版本：

[https://github.com/2dust/v2rayN/releases](https://github.com/2dust/v2rayN/releases)


> [!TIP]
> v2rayN is the desktop version. For the mobile version, please visit the v2rayNG \
> v2rayN 是电脑版，手机版请访问 v2rayNG
>
> https://github.com/2dust/v2rayNG

---

## Documentation / 使用文档

Read the Wiki for usage guides and configuration details.

请阅读 Wiki 获取使用说明和配置教程。

[https://github.com/2dust/v2rayN/wiki](https://github.com/2dust/v2rayN/wiki)

For Russian-speaking users: recommended connection settings are in [`docs/ru-variant-c-stealth.md`](docs/ru-variant-c-stealth.md).

Рекомендуемые настройки подключения: [`docs/ru-variant-c-stealth.md`](docs/ru-variant-c-stealth.md).

---

## Supported Platforms / 支持平台

| Platform / 平台 | x64 | x86 | arm64 | riscv64 | loong64 | ppc64le |
| --- | --- | --- | --- | --- | --- | --- |
| Windows | ✅ | ✅ | ✅ | - | - | - |
| Linux | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |
| macOS | ✅ | - | ✅ | - | - | - |

Linux x64, ARM64, and PPC64LE builds require **glibc 2.39 or later** for the bundled SQLite library.

Minimum OS requirements: [Release files introduction](https://github.com/2dust/v2rayN/wiki/Release-files-introduction) / 最低系统要求：[发布文件介绍](https://github.com/2dust/v2rayN/wiki/Release-files-introduction)

---

## GPG Verification / GPG 签名校验

Release files are signed with GPG to verify authenticity and integrity, helping prevent mirror, ISP, or CDN hijacking.

发布文件已使用 GPG 签名，可用于校验文件真实性与完整性，预防镜像站、运营商或 CDN 劫持。

### Fingerprint / 公钥指纹

```text
7694 5E9F 3E9A 168F 8070 F195 805D 661C
134D FAF6 8903 C199 463C 31E5 AE90 3AE0
```

---

## Community / 社区

Telegram Group / Telegram 群组：

[https://t.me/v2rayN](https://t.me/v2rayN)

Telegram Channel / Telegram 频道：

[https://t.me/github_2dust](https://t.me/github_2dust)
