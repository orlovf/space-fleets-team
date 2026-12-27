# F-05.1 · Допуск профилей и сборка фабрик

27.12.2026 · `feature/f05-profiles` относительно `develop` (`1bf54f7`). Добавлено 4 файла, изменено 18, удалено 0, включая документацию и новые файлы рабочего дерева. [План](f05-additional-rules-plan.md) · [Решения 23–25](../docs/ai/DECISIONS.md#f05-working) · [Контракт](../docs/ai/CONTRACTS.md#f05-profiles).

## Реализация и проверка

| Требование | Реализация | Свидетельство |
|---|---|---|
| 23. Допуск полного профиля | [BattleRules](../src/SpaceFleets.BattleEngine/BattleRules.cs) задаёт неизменяемый список. LocalBattleSetup передаёт его в RuleProfileCatalog. Оба используют RuleProfile.Canonicalize. Подбор сохраняет согласованный профиль игроков. | BattleRulesTests, LocalBattleSetupTests и тесты Matchmaking проверяют единственный basic v2, регистр, версии, лимиты, повтор правила, порядок, текст, единицы и лишний параметр. Перестановка параметров проверена на данных тестового профиля, у basic v2 параметров нет. |
| 24. Привязка фабрик | BattleRules.Build связывает профиль и MotionCommands. BattleState.FromRules проверяет готовый мир. ForReplay использует тот же Build со свежими фабриками без ботов. Реализации четырёх команд сохранены. | BattleReadyTests проверяют подмену содержимого под известным ключом и попытку исполнить расширение с базовой сборкой. Снимок 0 остаётся доступен, OpenTick и пустой Advance отклонены, вход закрыт. BattleJourneyTests сравнивают повтор с исходными снимками и результатом. |
| 25. Изоляция Scope | [LocalBattleSetup](../src/SpaceFleets.LocalHost/LocalBattleSetup.cs) проверяет профиль до регистрации ресурсов. Ленивый ключ Rules разрешает Commands после финальных подмен. Starter сверяет экземпляр фабрик до приёма сессии. | LocalBattleSetupTests и LocalBattleTests проверяют два боя, подмену StartMove, однократное разрешение, конфликт регистраций с освобождением ресурса и отказ чужой сборке без опроса ботов. |

Проверка настроек зеркального старта перенесена из BattleSetupOptions в BattleWorldSettings в Contracts, чтобы BattleInit и BattleEngine использовали одинаковые ограничения без ссылки друг на друга. Проверены неверная ширина и наличие пустого бака у второго корабля базового боя. Порядок [событий](../docs/ai/EVENTS.md) сохранён. При отказе подготовки приём приказов не открывается.

## Проверки

SDK 10.0.107. Итоговые команды из корня проекта, переменные первой строки относятся к Release-сборке.

```sh
DOTNET_PROCESSOR_COUNT=2 MSBUILDDISABLENODEREUSE=1 Configuration=Release ContinuousIntegrationBuild=true EnableProjectDataOnBuild=false UseSharedCompilation=false dotnet build SpaceFleets.slnx -c Release --no-restore -m:1
Configuration=Release ContinuousIntegrationBuild=true dotnet format SpaceFleets.slnx --verify-no-changes --no-restore
python3 -m unittest discover -s .github/scripts
python3 .github/scripts/check_coverage_modules.py --results /tmp/space-fleets-ci.T4KZXk3g-results
git diff --check develop
python3 .codex/hooks/harness_gate.py verify
```

Release без предупреждений и ошибок. Форматирование, 15 тестов Python и проверка diff прошли. Штатный скрипт выполнил 438/438 тестов Release, без пропусков. По проектам прошли BattleEngine 138, BattleInit 126, Contracts 6, Integration 103, LocalHost 8 и Matchmaking 57. Verify успешно собрал Debug и выполнил те же 438 тестов.

| Модуль | Строки | Ветвления |
|---|---:|---:|
| BattleEngine | 579/579 | 360/360 |
| BattleInit | 403/403 | 180/180 |
| Contracts | 158/158 | 120/120 |
| LocalHost | 235/235 | 86/86 |
| Matchmaking | 392/392 | 160/160 |

При отдельном запуске VSTest песочница запретила открытие сокета (`SocketException (13)`). Штатные прогоны CI и verify завершились успешно. Для однопоточной сборки отключена запись служебных данных расширения VS Code за пределы проекта. После первого замера 234/235 в LocalHost добавлена сверка публичного Basic с каталогом и подбором. Итоговый замер выполнен в свежем каталоге без исключений.

## Ревью и границы

**Ship** для человеческого ревью F-05.1. По замечанию P3 в BattleRulesTests добавлена явная проверка третьего параметра при сохранении версии и идентификатора правила. Блокирующих замечаний нет.

Публично исполняется только basic v2. Регистраций дополнительных механик нет. Проверки совместимых вкладов одного действия и конфликта списаний относятся к F-05.2. Топливо, боезапас, заправка, метеориты и проверка полной матрицы сочетаний остаются в последующих PR. Повтор воспроизводит штатные фабрики текущей версии движка, произвольные локальные подмены не сериализуются.

## 27.12.2026 · P3 об изоляции подмен через configure

[Замечание независимого ревью](f05-profiles-review.md) относится к общему изменяемому экземпляру Commands. В документации CreateFactory и [контракте](../docs/ai/CONTRACTS.md#f05-profiles) закреплена обязанность создавать экземпляры с состоянием и их изменяемые зависимости отдельно для каждого Scope. Контейнер и игровой цикл не изменены. Ответственность за захваченные делегатом объекты остаётся у автора configure.

В [LocalBattleTests](../tests/SpaceFleets.Integration.Tests/LocalBattleTests.cs) добавлен ConfiguredCommandsKeepIndependentCountersAfterOtherBattleDisposes. Одна конфигурация создаёт два боя с начальной скоростью 10. У каждой фабрики собственный счётчик на два перемещения. После шага первого боя и освобождения его Scope второй сохраняет обе попытки и достигает X = 151 и 849. На втором шаге оба перемещения отклоняются, снимки кораблей поэлементно совпадают с предыдущими. Это проверяет и независимость счётчиков, и сохранение состояния фабрики между тиками одного боя.

**P3 закрыто.** Повторены команды из раздела проверок. Release без предупреждений и ошибок, CI и verify прошли по 439/439 тестов .NET, включая 104 интеграционных. Форматирование, 15 тестов Python и git diff --check develop прошли. Свежий OpenCover подтвердил все значения таблицы выше, 100% измеряемых строк и ветвлений каждого модуля.
