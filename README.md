# <img src="docs/brand/kraska-logo.svg" width="40" height="40" align="absmiddle" alt=""> kRASka

[![Последний релиз](https://img.shields.io/github/v/release/andrei-karpov/kRASka?label=%D1%80%D0%B5%D0%BB%D0%B8%D0%B7)](https://github.com/andrei-karpov/kRASka/releases/latest)
[![Загрузки файлов релизов](https://img.shields.io/github/downloads/andrei-karpov/kRASka/total?label=%D0%B7%D0%B0%D0%B3%D1%80%D1%83%D0%B7%D0%BA%D0%B8)](https://github.com/andrei-karpov/kRASka/releases)
[![Покрытие строк ядра 1.x](https://img.shields.io/endpoint?url=https%3A%2F%2Fandrei-karpov.github.io%2FkRASka%2Fcoverage%2Fbadge.json&label=%D0%BF%D0%BE%D0%BA%D1%80%D1%8B%D1%82%D0%B8%D0%B5%20%D1%8F%D0%B4%D1%80%D0%B0%201.x)](https://andrei-karpov.github.io/kRASka/coverage/)

kRASka — портативная консоль администрирования кластеров 1С:Предприятия для Windows и Linux x64. В одном дереве можно работать с несколькими серверами, управлять информационными базами и сеансами, настраивать счётчики и переносить профили безопасности через JSON.

[Windows x64 · ZIP](https://github.com/andrei-karpov/kRASka/releases/download/v2.0.1/kRASka-2.0.1-win-x64.zip) · [Linux x64 · TAR.GZ](https://github.com/andrei-karpov/kRASka/releases/download/v2.0.1/kRASka-2.0.1-linux-x64.tar.gz)

**kRASka 2.0.1** работает без .NET и папки `compat`. В каждом архиве два файла — программа и `README.md`.

![Информационные базы и дерево кластера](docs/images/console.png)

## Возможности

| Задача | Возможности |
| --- | --- |
| Кластеры | Управление рабочими серверами, администраторами агента и кластера, требованиями назначения функциональности и настройками сервисов. |
| Потребление ресурсов | Настройка счётчиков и ограничений. Выбор счётчика в дереве показывает значения по потребителям. |
| Информационные базы | Регистрация, изменение параметров и снятие регистрации с сохранением данных в СУБД. Для создания физической базы предусмотрена отдельная команда. |
| Сеансы и соединения | Фильтрация и пакетное завершение сеансов, отключение соединений, просмотр процессов, менеджеров и блокировок. |
| Профили безопасности | Настройка шести видов разрешений. Расчёт хеша по файлу обработки, отчёта или компоненты. Экспорт и восстановление профиля через JSON. |
| Списки | Поиск, сортировка, выбор колонок и автообновление. Выгрузка выбранных строк или отфильтрованного списка в CSV, XLSX, JSON и JSONL. |
| Инструменты | Команды RAC и переменные, журнал с экспортом в JSONL, локальный запуск RAS. В Windows доступно управление службой RAS. |

## Запуск

| Система | Требования | Запуск |
| --- | --- | --- |
| Windows x64 | Microsoft Edge WebView2 Runtime | `kRASka.exe` |
| Linux x64 | Графический сеанс, GTK 3 и WebKitGTK 4.1 | `./kRASka` |

Для подключения через RAS нужен локальный клиент RAC из поставки 1С. Консоль определяет доступные команды и поля по справке выбранного RAC. Состав операций зависит от версии платформы и прав администратора. Для входа текущей учётной записью Windows через COM нужен зарегистрированный `V83.COMConnector` x64 той же версии, что и сервер.

При обновлении сохраните `workspace.json`, `settings.json` и каталог `logs`. По умолчанию они находятся рядом с программой. Другой каталог задаётся переменной окружения `KRASKA_STATE_DIR`.

## Профили безопасности

Через RAC/RAS можно сохранить профиль в JSON без пересчёта контрольных сумм. Если значение нестандартное, kRASka укажет имя разрешения и путь к полю. Пропущенный `hash` или некорректный Base64 в разрешении внешнего модуля или компоненты нужно исправить перед обратной загрузкой, в том числе из резервной копии.

При обновлении из JSON консоль потребует сохранить резервную копию. Разрешения, отсутствующие в файле, будут удалены. Общей транзакции у импорта нет.

## Руководство

- [Изменения в 2.0.1](https://andrei-karpov.github.io/kRASka/preview/) · [Все выпуски](https://github.com/andrei-karpov/kRASka/releases)
- [Установка и обновление](https://andrei-karpov.github.io/kRASka/installation/)
- [Подключения и авторизация](https://andrei-karpov.github.io/kRASka/connections/)
- [Администрирование и блокировки ИБ](https://andrei-karpov.github.io/kRASka/administration/)
- [Профили безопасности и JSON](https://andrei-karpov.github.io/kRASka/security-profiles/)
- [Справочник полей](https://andrei-karpov.github.io/kRASka/fields-and-limits/) · [HTML для локального просмотра](docs/fields-and-limits.html)
