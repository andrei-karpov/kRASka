<img src="docs/brand/kraska-logo.svg" width="72" alt="Логотип kRASka">

# kRASka

[![Последний выпуск](https://img.shields.io/github/v/release/andrei-karpov/kRASka?style=flat-square&logo=github&label=release&color=A8501F)](https://github.com/andrei-karpov/kRASka/releases/latest)
[![Звёзды](https://img.shields.io/github/stars/andrei-karpov/kRASka?style=flat-square&logo=github)](https://github.com/andrei-karpov/kRASka/stargazers)
[![Скачивания файлов всех выпусков](https://img.shields.io/github/downloads/andrei-karpov/kRASka/total?style=flat-square&logo=github&color=2878B5)](https://github.com/andrei-karpov/kRASka/releases)
[![Покрытие строк Core](https://andrei-karpov.github.io/kRASka/coverage/badge.svg)](https://andrei-karpov.github.io/kRASka/coverage/)

Портативная консоль администрирования 1С:Предприятия для Windows и Linux x64. Управление кластерами через RAC/RAS, независимые подключения к нескольким серверам, перенос профилей безопасности через JSON. В Windows доступен вход текущей учётной записью ОС через COM.

[Документация](https://andrei-karpov.github.io/kRASka/) · [Скачать kRASka](https://github.com/andrei-karpov/kRASka/releases/latest)

![Информационные базы и дерево кластера](docs/images/console.png)

## Возможности

| Задача | Возможности |
| --- | --- |
| Администрирование кластера | Кластеры, рабочие серверы, администраторы агента и кластера, требования назначения функциональности и настройки сервисов. |
| Потребление ресурсов | Настройка счётчиков и ограничений. Счётчики в дереве кластера, текущие значения по потребителям в таблице справа. |
| Информационные базы | Регистрация, изменение параметров и снятие регистрации. Физическое создание базы СУБД выполняется отдельной командой; снятие регистрации сохраняет данные СУБД. Авторизация администратора задаётся отдельно для каждой базы. |
| Сеансы и соединения | Фильтрация сеансов, пакетное завершение сеансов и отключение соединений; просмотр процессов, менеджеров, сервисов и блокировок. |
| Профили безопасности | Свойства профиля и шесть видов ACL: каталоги, COM-классы, внешние компоненты, внешние модули, приложения и интернет-ресурсы. Экспорт и импорт полного состояния через JSON. |
| Работа со списками | Поиск, сортировка, выбор колонок и автообновление. Экспорт выбранных строк или отфильтрованного списка в CSV, XLSX, JSON и JSONL. |
| Инструменты | Просмотр и выполнение команд выбранного RAC, переменные команд, журнал с экспортом в JSONL, запуск локального RAS. Управление службой RAS Windows доступно в Windows. |

Доступные команды, поля и варианты значений определяются по справке выбранного RAC. Можно выбрать инструменты веток 8.3, 8.5 и более новых версий; состав операций зависит от платформы, транспорта и прав администратора. В Linux применяется RAC/RAS.

Импорт JSON обновляет полное состояние профиля: отсутствующие записи ACL удаляются. Для обновления требуется резервная копия; общей транзакции импорта нет.

## Запуск

Среда .NET и инструменты платформы 1С устанавливаются отдельно.

| Система | Требования |
| --- | --- |
| Windows x64 | .NET 8 Desktop Runtime x64 (`Microsoft.WindowsDesktop.App 8.0.x`). Запуск: `kRASka.exe`. |
| Linux x64 | .NET 8 Runtime (`Microsoft.NETCore.App 8.0.x`), X11 или Wayland с XWayland, библиотеки X11, fontconfig и GTK 3 для файловых диалогов. Запуск: `./kRASka`. |

Требования к инструментам 1С, хранению паролей и каталогу настроек приведены в [инструкции по установке](https://andrei-karpov.github.io/kRASka/installation/).

## Руководство

- [Подключения и авторизация](https://andrei-karpov.github.io/kRASka/connections/)
- [Администрирование и блокировки ИБ](https://andrei-karpov.github.io/kRASka/administration/)
- [Профили безопасности и JSON](https://andrei-karpov.github.io/kRASka/security-profiles/)
- [Справочник полей и границы использования](https://andrei-karpov.github.io/kRASka/fields-and-limits/)

Исходники документации находятся в [docs](docs/index.md). Для локального открытия доступен [HTML-справочник](docs/fields-and-limits.html).
