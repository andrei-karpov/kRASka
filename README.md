# <img src="docs/brand/kraska-logo.svg" width="40" height="40" align="absmiddle" alt=""> kRASka

[![Последний релиз](https://img.shields.io/github/v/release/andrei-karpov/kRASka?label=%D1%80%D0%B5%D0%BB%D0%B8%D0%B7)](https://github.com/andrei-karpov/kRASka/releases/latest)
[![Загрузки файлов релизов](https://img.shields.io/github/downloads/andrei-karpov/kRASka/total?label=%D0%B7%D0%B0%D0%B3%D1%80%D1%83%D0%B7%D0%BA%D0%B8)](https://github.com/andrei-karpov/kRASka/releases)
[![Покрытие строк ядра](https://img.shields.io/endpoint?url=https%3A%2F%2Fandrei-karpov.github.io%2FkRASka%2Fcoverage%2Fbadge.json&label=%D0%BF%D0%BE%D0%BA%D1%80%D1%8B%D1%82%D0%B8%D0%B5%20%D1%8F%D0%B4%D1%80%D0%B0)](https://andrei-karpov.github.io/kRASka/coverage/)

Портативная консоль администрирования 1С:Предприятия для Windows и Linux x64. Управление кластерами через RAC/RAS, независимые подключения к нескольким серверам, перенос профилей безопасности через JSON. В Windows доступен вход текущей учётной записью ОС через COM.

[Документация](https://andrei-karpov.github.io/kRASka/) · [Скачать kRASka](https://github.com/andrei-karpov/kRASka/releases/latest)

В [предварительном выпуске 2.0.0-alpha.2](https://github.com/andrei-karpov/kRASka/releases/tag/v2.0.0-alpha.2) можно [вычислить и обновить хеш разрешения по файлу](https://andrei-karpov.github.io/kRASka/preview/#file-hash). Кнопка «Из файла…» доступна в свойствах внешних модулей и компонент. Для запуска предварительной версии действуют [отдельные требования](https://andrei-karpov.github.io/kRASka/preview/#installation).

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

## Запуск стабильной версии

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
