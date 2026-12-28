# F-05.7 · Геометрия пути летящего тела

28.12.2026 · Согласованный план. Ветка `feature/f05-contact-paths`, база `develop` и HEAD — `b1420c3` (F-05.6). [План этапа](f05-additional-rules-plan.md) · [Решения 15 и 28](../docs/ai/DECISIONS.md#f05-working) · [Контакты F-04](../docs/ai/CONTRACTS.md#f04-collisions).

1. В BattleEngine выделить внутренний неизменяемый FlightPath с координатами начала и конца, радиусом и EndFraction. Адаптер RocketPath копирует поля, включая Start.Radius, без пересчёта по скорости.
2. Передавать FlightPath и ShipPath в ContactTime.First. В CollisionResolver.Candidates адаптировать путь один раз на ракету. Сохранить математику, фильтры, порядок контактов, обработку потерь и окно 10⁻⁹. Публичные контракты, метеориты, профили и события вне объёма.
3. Проверить прямой вход без стрелка и отдельно соответствие полей адаптера. Сохранить контрольные значения ContactTimeTests, CollisionResolverTests, MotionPrecisionTests и A1–A3. Проверить касания и промахи с обеих сторон, остановку, контакт в момент выхода, перестановки, события, траектории и исходы.
4. После согласования выполнить Release-сборку, dotnet format --verify-no-changes, тесты .NET и Python, штатный check_coverage_modules.py по свежим результатам, git diff --check develop и python3 .codex/hooks/harness_gate.py verify. Обновить документацию и провести ревью.

## Реализация и контрольные значения

Относительно develop добавлено 3 файла, изменено 8, удалено 0, включая документацию. [FlightPath](../src/SpaceFleets.BattleEngine/FlightPath.cs) хранит шесть чисел без идентификаторов. В Candidates преобразование выполняется перед внутренним циклом. Сопоставление полей не содержит арифметики. В ContactTime изменён источник данных, сохранён порядок операций. Фильтры и сортировка принадлежат CollisionResolver. Публичные контракты и профили не менялись.

По свежим TRX из полного Release-прогона прошли все перечисленные сценарии. После исключения только адаптации вызовов текст ContactTimeTests и CollisionResolverTests совпал с develop. Контрольные значения и допуски не менялись.

| Проверка | Результат |
|---|---|
| FlightPathTests, 4 | Точное копирование дробных координат, исходного радиуса и доли 0,375. Без стрелка касание в 0,25 и промах на один представимый шаг с обеих сторон. После остановки корабля контакт в 0,5 и на выходе в 0,75, за границей контакта нет. |
| ContactTimeTests, 26 · A2 | Близкие касания в начале и конце пути, обратное направление, перенос координат, движущаяся цель, остановка и выход с нулевой длительностью. |
| CollisionResolverTests, 15 · A2 | Ранняя потеря цели и следующий контакт в 0,16 и 0,76. Одновременные потери в 0,4, граница окна и отсутствие цепного объединения. Перестановки кораблей и ракет сохраняют порядок событий. |
| MotionPrecisionTests, 13 · A1 и A3 | На шаге 30 цель в X = 922, EndFraction = 1 и Elimination. На 1200 различаются попадание, взаимная гибель и промах. Точная остановка у стены сохраняет нулевую скорость после поворота, недолёт сохраняет движение. |
| BattleJourneyTests, 2 | Контроль финала на тике 28, 29 снимков с нулевого, повтор без повторного исполнения и сравнение воспроизведения. |

## Проверки и ревью

```sh
DOTNET_PROCESSOR_COUNT=2 MSBUILDDISABLENODEREUSE=1 Configuration=Release ContinuousIntegrationBuild=true EnableProjectDataOnBuild=false UseSharedCompilation=false dotnet build SpaceFleets.slnx -c Release --no-restore -m:1
Configuration=Release ContinuousIntegrationBuild=true dotnet format SpaceFleets.slnx --verify-no-changes --no-restore
python3 -m unittest discover -s .github/scripts
python3 .github/scripts/check_coverage_modules.py --results /tmp/space-fleets-ci.T4KZXk3g-results
git diff --check develop
python3 .codex/hooks/harness_gate.py verify
```

Release без предупреждений и ошибок. Форматирование, 15 тестов Python и проверка diff прошли. CI выполнил 533/533 теста .NET. Измеряемое покрытие по свежим OpenCover составляет 100% в каждом модуле.

| Модуль | Строки | Ветвления |
|---|---:|---:|
| BattleEngine | 752/752 | 446/446 |
| BattleInit | 414/414 | 178/178 |
| Contracts | 203/203 | 174/174 |
| LocalHost | 252/252 | 92/92 |
| Matchmaking | 392/392 | 160/160 |

**Ship** для человеческого ревью. Независимое статическое ревью не выявило замечаний. Будущий источник пути должен передать уже обрезанную конечную точку и долю исходного тика. Расписание, смешанные пары и потери F-05.8–9 не реализовывались и не проверялись.
