# F-05.2 · Черновики действий и тика

27.12.2026 · `feature/f05-action-drafts` относительно `develop` (`2677d99`). Добавлено 5 файлов, изменено 7, удалено 0 с учётом рабочего дерева. [План](f05-additional-rules-plan.md) · [Решения 24–27](../docs/ai/DECISIONS.md#f05-working) · [Контракт](../docs/ai/CONTRACTS.md#f05-action-drafts).

## Проверка реализации

- 24–25. BattleRules собирает две типизированные цепочки ActionPipeline при создании набора фабрик. [ActionPipelineTests](../tests/SpaceFleets.BattleEngine.Tests/ActionPipelineTests.cs) проверяют пустую цепочку, одиночную замену, сортировку по приоритету и Ordinal, единственный вызов базы, конфликт двух владельцев записи и двух замен, остановку при отказе и исключении. Внутренние вклады проверены тестовыми командами. Публичный профиль basic v2 использует прежние команды.
- 26–27. BattleState создаёт TickDraft. MotionStep исполняет действия на отдельных ShipMotionAdapter и ShipWeaponAdapter. Проверена явная ветка StartMove и защита от некорректного внутреннего пакета. При отказе первого движения восстанавливается скорость и исправляется событие запуска. Остальные поля остаются в текущей версии корабля.
- [ActionDraftTests](../tests/SpaceFleets.BattleEngine.Tests/ActionDraftTests.cs) проверяют сохранение поворота на 90° и ракеты при отказе движения, отсутствие ракеты при позднем отказе Fire, сохранение движения до Y = 245 и откат всего тика при исключении в обеих цепочках. Отдельная проверка изменяет поле после регистрации запуска и обнаруживает восстановление старой записи целиком.
- На пути от X = 622 до стены X = 625 первый ход достигает 624. Пробный ход с долей 0,5 отклонён, скорость 20 и Run.Steps = 1 сохранены. Следующий успешный ход достигает стены с той же долей и сбрасывает Run. Регрессии F-04 и F-05.1 включены в полный прогон.

## Проверки

SDK 10.0.107. Из корня выполнены команды

```sh
DOTNET_PROCESSOR_COUNT=2 MSBUILDDISABLENODEREUSE=1 Configuration=Release ContinuousIntegrationBuild=true EnableProjectDataOnBuild=false UseSharedCompilation=false dotnet build SpaceFleets.slnx -c Release --no-restore -m:1
Configuration=Release ContinuousIntegrationBuild=true dotnet format SpaceFleets.slnx --verify-no-changes --no-restore
python3 -m unittest discover -s .github/scripts
python3 .github/scripts/check_coverage_modules.py --results /tmp/space-fleets-ci.T4KZXk3g-results
git diff --check develop
python3 .codex/hooks/harness_gate.py verify
```

Release без предупреждений и ошибок. Форматирование, diff и 15 тестов Python прошли. CI выполнил 452/452 теста Release, включая 151 BattleEngine и 104 интеграционных. Verify проверяет сборку и полный набор тестов Debug.

| Модуль | Строки | Ветвления |
|---|---:|---:|
| BattleEngine | 622/622 | 388/388 |
| BattleInit | 403/403 | 180/180 |
| Contracts | 158/158 | 120/120 |
| LocalHost | 235/235 | 86/86 |
| Matchmaking | 392/392 | 160/160 |

**Ship** для человеческого ревью. Независимое статическое ревью не выявило блокирующих замечаний. Реальные дополнительные правила и их сочетания вне F-05.2. Команды должны менять только черновики, произвольные внешние эффекты не откатываются.

## 27.12.2026 · Закрытие P3 после ревью

Выбран внутренний FireContext с IWeapon и RocketId. Полная замена остаётся доступной без изменения MotionCommands, базового FireCommand и общего ActionPipeline. MotionStep отбрасывает тик при чужом ID до публикации запуска. Два сценария FireTests подтверждают корректную передачу разных ID и откат при повторном использовании ID предыдущего приказа. [Контрольное ревью](f05-action-drafts-review.md) завершено с вердиктом Ship.

После исправления относительно develop добавлено 6 файлов, изменено 8, удалено 0. Повторены команды из раздела проверок. Сборка Release без предупреждений и ошибок, 454/454 теста .NET, включая 153 BattleEngine, 15/15 тестов Python. Форматирование и diff прошли. Свежий замер BattleEngine дал 626/626 строк и 390/390 ветвлений. Значения остальных четырёх модулей совпали с таблицей выше.
