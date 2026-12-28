# F-05.8 · Создание и полёт метеоритов

28.12.2026 · `feature/f05-meteor-flight` относительно `develop` (`ac3f584`). Добавлено 6 файлов, изменено 11, удалено 0, включая документацию. [План](f05-additional-rules-plan.md) · [Решения 9–15 и 26–29](../docs/ai/DECISIONS.md#f05-working) · [Контракт](../docs/ai/CONTRACTS.md#f05-meteor-flight).

## Реализация

- Contracts определяет MeteorId, MeteorSnapshot, MeteorPath и событие MeteorCreated. BattleSnapshot учитывает порядок и содержимое обеих новых коллекций при сравнении и хешировании.
- В BattleEngine внутренний вариант BattleRules.Build принимает неизменяемое расписание. После выстрелов SpawnMeteorsCommand передаёт объекты в TickDraft через операцию добавления. Состояние полёта принадлежит BattleState. Исключение до фиксации отбрасывает новую волну вместе с тиком.
- FlightPath.Project сохраняет ракетную проекцию, FlightPath.ProjectDown вычисляет вертикальный путь метеорита от старта. Путь вышедшего объекта сохраняется на один тик. Формулы ракетного движения сохранены.

## Контрольные сценарии

[Тесты движка](../tests/SpaceFleets.BattleEngine.Tests/MeteorFlightTests.cs) и [тесты контрактов](../tests/SpaceFleets.Contracts.Tests/MeteorSnapshotTests.cs) добавили 11 случаев.

| Тик | Подтверждённое поведение при seed 0 на поле 1000 × 600 |
|---|---|
| 0–99 | Пустые коллекции, волн нет |
| 100 | Два ID первой волны. X = 50 и 950, путь Y от 600 до 590. При наличии выстрела два MeteorCreated следуют за ShipFired до ObjectsMoved |
| 101 | Y = 580, начало пути совпадает с предыдущим концом |
| 159 | Центры на Y = 0 остаются в поле до конца тика |
| 160–161 | Оба пути выхода с долей 0 сохранены на 160, активных объектов нет, на 161 пути пусты |
| 200 | Вторая пара с X = 250 и 750 |
| 1200 | Двенадцатая пара с X = 450 и 550, итог TickLimit. Исключение часов при расчёте исхода сохраняет снимок 1199 |

Проверены повтор тиков 100, 160 и 1200 без дубликатов, выход на половине шага при высоте 605, одновременное присутствие двух волн при высоте 1200. Для seed −1, Int32.MinValue и Int32.MaxValue первые две левые координаты соответственно (450, 200), (400, 150) и (100, 300). Чередование двух боёв с общей стратегией сверено с независимым прогоном по снимкам до тика 200. Нулевой и отрицательный периоды отклоняются. Поле шириной 199 не допускается для полос радиуса 10.

## Проверки

```sh
DOTNET_PROCESSOR_COUNT=2 MSBUILDDISABLENODEREUSE=1 Configuration=Release ContinuousIntegrationBuild=true EnableProjectDataOnBuild=false UseSharedCompilation=false dotnet build SpaceFleets.slnx -c Release --no-restore -m:1
Configuration=Release ContinuousIntegrationBuild=true dotnet format SpaceFleets.slnx --verify-no-changes --no-restore
python3 -m unittest discover -s .github/scripts
python3 .github/scripts/check_coverage_modules.py --results /tmp/space-fleets-ci.T4KZXk3g-results
git diff --check develop
python3 .codex/hooks/harness_gate.py verify
```

Release без предупреждений и ошибок. Форматирование, проверка diff и 15 тестов Python прошли. Штатный скрипт выполнил 544/544 теста .NET Release, включая 198 BattleEngine. Свежие результаты OpenCover подтвердили 100% измеряемых строк и ветвлений.

| Модуль | Строки | Ветвления |
|---|---:|---:|
| BattleEngine | 808/808 | 466/466 |
| BattleInit | 414/414 | 178/178 |
| Contracts | 213/213 | 178/178 |
| LocalHost | 252/252 | 92/92 |
| Matchmaking | 392/392 | 160/160 |

**Ship** для человеческого ревью. Независимая статическая проверка замечаний не выявила. Публичные профили не включают метеориты. Внутренние тесты включают расписание напрямую. Столкновения метеоритов, потери и смешанные группы контактов остаются за границей F-05.8.

## 28.12.2026 · Исправление P2 и повторная проверка

На macOS arm64, SDK 10.0.107, до изменения движка добавлены пять случаев VerticalExitPreservesRepresentableOffsetsAtTheBoundary. Команда `python3 .codex/hooks/harness_gate.py verify` завершилась с кодом 1. В BattleEngine прошли 199 из 203 тестов. При высотах на один и восемь шагов double ниже 600 в тике 159 оставались два объекта вместо нуля. При симметричных отклонениях вверх терялся положительный Y. Точное значение 600 прошло.

Допуск от полной дистанции 600 превышал отклонение 2⁻⁴⁰. В FlightPath.ProjectDown знак проекции от старта определяет выход до обрезки. Доля пути при выходе равна отношению Y в начале шага к длине шага. Угловая проекция RocketFlight и LinearPath.Clip при исправлении не менялись. [Контрольное ревью и результаты временной программы](f05-meteor-flight-review.md#p2-recheck).

После исправления относительно develop добавлено 7 файлов, изменено 12, удалено 0. Повторная Release-сборка прошла без предупреждений и ошибок. Форматирование, 15 тестов Python и проверка diff успешны. В свежих TRX 549/549 тестов Release, включая 203 BattleEngine. OpenCover подтвердил 811/811 строк и 468/468 ветвлений BattleEngine, значения остальных модулей совпали с таблицей выше. Все пять модулей достигли 100% по обеим метрикам.
