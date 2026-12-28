# F-05 · Итоговый аудит дополнительных правил боя

28.12.2026 · **Ship** · проверен `3d522e1` после PR #48.

Все десять подзадач соответствуют критериям приёмки. Можно завершать F-05 после человеческого ревью и переходить к планированию F-06. **Обязательных исправлений нет.** В проверенных сценариях не обнаружено новых дефектов движка или регрессий F-01–F-04. Два пробела P2 в проверке итогов боя закрыты. На объединённой ревизии тесты вновь обнаружили все десять подмен, включая одинаковое искажение в игре и повторе.

| Что определило заключение | Свидетельство |
|---|---|
| Совместимость правил | 12 разрешённых сочетаний проходят от заявок до результата и повтора. Четыре сочетания заправки без топлива отклонены. |
| Атомарность и изоляция | Отказы отдельных команд, сбой перед фиксацией, потеря подтверждения после неё и чередование двух боёв проверяются раздельно. |
| База F-04 | Реализации четырёх команд сохранены. Для победы на тике 28 проверены все 29 кадров. На тике 1200 проверены три исхода. |
| Готовность к защите | Можно показать замену фабрики в Scope и композицию ограничений. Добавление нового типа правила требует работы с каталогом и сборкой движка. |

## Границы и источники

[Запрос](../docs/ai/PROMPTS.md#f05-final-audit) · [План](f05-additional-rules-plan.md) · [29 решений](../docs/ai/DECISIONS.md#f05-working) · [Контракты](../docs/ai/CONTRACTS.md#f05-profiles) · [События](../docs/ai/EVENTS.md) · [Дорожная карта](../docs/ai/ROADMAP.md) · [Архитектура](../docs/ai/rules/architecture.md) · [Критерии готовности](../docs/ai/rules/definition-of-done.md).

Сверены [аудит F-02](f02-final-audit.md), [аудит F-03](f03-final-audit.md), [исправление доставки отмен](f03-cancellation-delivery.md), [аудит F-04](f04-final-audit.md), все десять пар отчётов ниже и [журнал регрессий](../docs/ai/GOTCHAS.md). Три независимые статические проверки охватили ресурсы и команды, геометрию и контакты, сквозной сценарий и повтор. Проверки сборки, покрытия и подмен выполнены отдельно на общем срезе.

Ветка аудита `docs/f05-final-audit`. На начало работы дерево чистое, HEAD, локальные `develop` и `origin/develop` совпадают с [3d522e145c662123baededc44b0e1540eea04ede](https://github.com/orlovf/space-fleets-team/commit/3d522e145c662123baededc44b0e1540eea04ede). База — `ef2d522` после PR #37. В `ef2d522..HEAD` изменено **98 файлов** (+65 новых, 33 изменены, 0 удалено), 6355 добавленных и 231 удалённая строка. Из них 33 файла src, 38 tests, 21 swarm-report, 5 docs и один в .memory-bank. После принятия плана в `1bf54f7..HEAD` затронуто 96 файлов (64 новых, 32 изменены, 0 удалено). Сам план с #38 не менялся.

### История слияний

Номера PR и имена веток взяты из `git log --first-parent --format="%h %s" ef2d522..HEAD`. Коммиты каждой ветки перечислены в порядке `git log --reverse --no-merges --format=%h M^1..M`. Для каждого слияния M дерево совпало с деревом второго родителя. Число файлов относится к `git diff --name-only M^1 M`. Повторно изменённые пути нельзя суммировать по строкам. Статусы удалённых проверок GitHub не запрашивались.

| Этап | PR и ветка | Коммиты ветки | Слияние | Файлов |
|---|---|---|---|---:|
| План | [#38](https://github.com/orlovf/space-fleets-team/pull/38) · `docs/f05-additional-rules-plan` | `7f5075d` `119c764` | `1bf54f7` | 4 |
| F-05.1 | [#39](https://github.com/orlovf/space-fleets-team/pull/39) · `feature/f05-profiles` | `f2deb69` | `2677d99` | 22 |
| F-05.2 | [#40](https://github.com/orlovf/space-fleets-team/pull/40) · `feature/f05-action-drafts` | `e429b58` | `c2b6c05` | 14 |
| F-05.3 | [#41](https://github.com/orlovf/space-fleets-team/pull/41) · `feature/f05-fuel` | `5623426` `2599f74` `f0ed2ff` `47fc0a8` | `09bae04` | 18 |
| F-05.4 | [#42](https://github.com/orlovf/space-fleets-team/pull/42) · `feature/f05-missiles` | `52df94e` `e1c452c` `4e1c7d8` `33e60f7` | `116465e` | 19 |
| F-05.5 | [#43](https://github.com/orlovf/space-fleets-team/pull/43) · `feature/f05-refuel-orders` | `0adaa8e` `bdd1cdd` `a99b535` `72a3a66` | `2f12ee4` | 22 |
| F-05.6 | [#44](https://github.com/orlovf/space-fleets-team/pull/44) · `feature/f05-refuel` | `0d7cef7` `9ccd8d2` `b7f09ed` `67b5f0d` | `b1420c3` | 19 |
| F-05.7 | [#45](https://github.com/orlovf/space-fleets-team/pull/45) · `feature/f05-contact-paths` | `ca1921f` | `ac3f584` | 12 |
| F-05.8 | [#46](https://github.com/orlovf/space-fleets-team/pull/46) · `feature/f05-meteor-flight` | `b53e2eb` | `fc39c70` | 19 |
| F-05.9 | [#47](https://github.com/orlovf/space-fleets-team/pull/47) · `feature/f05-meteor-contacts` | `814d088` `4e50bcc` `8103b42` `34c24fa` | `dae1447` | 18 |
| F-05.10 | [#48](https://github.com/orlovf/space-fleets-team/pull/48) · `feature/f05-integration` | `de4caaa` `85f6973` `131a045` `ba79ed1` `d00230a` `12e1f72` | `3d522e1` | 14 |

## Десять подзадач и повторная проверка замечаний

По каждой строке проверены итоговый код, позитивный сценарий, граница допуска или отказ и результаты повторного прогона. Ссылки на отчёты отражают состояние именно на соответствующем этапе.

| Этап и материалы | Сверка с планом и текущим контрактом | Свидетельство на HEAD |
|---|---|---|
| F-05.1 · [Реализация](f05-profiles.md) · [Ревью](f05-profiles-review.md) | [Профиль](../docs/ai/CONTRACTS.md#f05-profiles). [RuleProfile](../src/SpaceFleets.Contracts/RuleProfile.cs) проверяет форму и канонизирует порядок. [RuleProfileCatalog](../src/SpaceFleets.Matchmaking/RuleProfileCatalog.cs) выбирает согласованный ключ. [BattleRules](../src/SpaceFleets.BattleEngine/BattleRules.cs#L77) сверяет полное описание, версию, параметры и единицы с каталогом. Мир проверяется до исполнения. | [BattleRulesTests](../tests/SpaceFleets.BattleEngine.Tests/BattleRulesTests.cs), [LocalBattleSetupTests](../tests/SpaceFleets.Integration.Tests/LocalBattleSetupTests.cs), [BattleReadyTests](../tests/SpaceFleets.Integration.Tests/BattleReadyTests.cs). P3 о совместном экземпляре закрыт договорённостью для configure в [LocalBattleSetup](../src/SpaceFleets.LocalHost/LocalBattleSetup.cs#L35) и независимыми счётчиками в [LocalBattleTests](../tests/SpaceFleets.Integration.Tests/LocalBattleTests.cs#L322). |
| F-05.2 · [Реализация](f05-action-drafts.md) · [Ревью](f05-action-drafts-review.md) | [Два уровня отката](../docs/ai/CONTRACTS.md#f05-action-drafts). [ActionPipeline](../src/SpaceFleets.BattleEngine/ActionPipeline.cs) собирает проверки, базу либо замену и списания. [TickDraft](../src/SpaceFleets.BattleEngine/TickDraft.cs) сохраняет независимые эффекты. P3 о потере контекста Fire устранён. [MotionStep](../src/SpaceFleets.BattleEngine/MotionStep.cs#L168) передаёт RocketId попытки и проверяет ID возвращённой ракеты. | [ActionPipelineTests](../tests/SpaceFleets.BattleEngine.Tests/ActionPipelineTests.cs), [ActionDraftTests](../tests/SpaceFleets.BattleEngine.Tests/ActionDraftTests.cs), [FireTests](../tests/SpaceFleets.BattleEngine.Tests/FireTests.cs#L25). Конфликт замен и владельцев ресурса, отказ до создания базы, поздний отказ, неверный ID и исключение покрыты. |
| F-05.3 · [Реализация](f05-fuel.md) · [Ревью](f05-fuel-review.md) | [Топливо](../docs/ai/CONTRACTS.md#f05-fuel). [FuelSettings](../src/SpaceFleets.Contracts/FuelSettings.cs) и [BattleWorld](../src/SpaceFleets.BattleInit/BattleWorld.cs) отделяют подготовку от исполнения. [FuelCommands](../src/SpaceFleets.BattleEngine/FuelCommands.cs) проверяет бак перед ходом и списывает за фактическое смещение. | [FuelSettingsTests](../tests/SpaceFleets.Contracts.Tests/FuelSettingsTests.cs), [FuelCommandTests](../tests/SpaceFleets.BattleEngine.Tests/FuelCommandTests.cs), [FuelTests](../tests/SpaceFleets.Integration.Tests/FuelTests.cs). Исчерпание, укороченный шаг, нулевой путь, отказ запуска и продолжение проверены. Отмеченное в отчёте неполное покрытие Matchmaking при параллельной сборке не повторилось в последовательном прогоне. |
| F-05.4 · [Реализация](f05-missiles.md) · [Ревью](f05-missiles-review.md) | [Боезапас](../docs/ai/CONTRACTS.md#f05-missiles). [MissileSettings](../src/SpaceFleets.Contracts/MissileSettings.cs) и [MissileCommands](../src/SpaceFleets.BattleEngine/MissileCommands.cs) задают личный запас. Ракета, событие и списание фиксируются вместе. | [MissileSettingsTests](../tests/SpaceFleets.Contracts.Tests/MissileSettingsTests.cs), [MissileCommandTests](../tests/SpaceFleets.BattleEngine.Tests/MissileCommandTests.cs), [MissileTests](../tests/SpaceFleets.Integration.Tests/MissileTests.cs). Проверены последняя ракета, пустой запас, повтор, отказ фабрики и отказ после создания ракеты. |
| F-05.5 · [Реализация](f05-refuel-orders.md) · [Ревью](f05-refuel-orders-review.md) | [Приём](../docs/ai/CONTRACTS.md#f05-refuel-orders). [RefuelSettings](../src/SpaceFleets.Contracts/RefuelSettings.cs), [BattleWorld](../src/SpaceFleets.BattleInit/BattleWorld.cs) и [BattleReadyMapper](../src/SpaceFleets.LocalHost/BattleReadyMapper.cs) сохраняют один нейтральный источник. [OrderInbox](../src/SpaceFleets.BattleEngine/OrderInbox.cs) отделяет очередь фаз от чисел enum в [ShipOrder](../src/SpaceFleets.Contracts/ShipOrder.cs). | [TankerWorldTests](../tests/SpaceFleets.BattleInit.Tests/TankerWorldTests.cs), [RefuelReadyTests](../tests/SpaceFleets.Integration.Tests/RefuelReadyTests.cs), [RefuelOrderTests](../tests/SpaceFleets.BattleEngine.Tests/RefuelOrderTests.cs). Квота 3N или 4N на сторону, повтор, конфликт и отказ всего пакета при переполнении. Без правила получаем UnsupportedAction. |
| F-05.6 · [Реализация](f05-refuel.md) · [Ревью](f05-refuel-review.md) | [Заправка](../docs/ai/CONTRACTS.md#f05-refuel). [RefuelCommand](../src/SpaceFleets.BattleEngine/RefuelCommand.cs) изменяет две локальные стороны переноса. [MotionStep](../src/SpaceFleets.BattleEngine/MotionStep.cs#L147) проверяет расстояние до движения и публикует величину успешной выдачи. | [RefuelCommandTests](../tests/SpaceFleets.BattleEngine.Tests/RefuelCommandTests.cs), [RefuelContentionTests](../tests/SpaceFleets.BattleEngine.Tests/RefuelContentionTests.cs), [RefuelTests](../tests/SpaceFleets.Integration.Tests/RefuelTests.cs). Радиус включительно, полный бак, пустой источник, выдача остатка, расход в тот же тик, конкуренция и смена порядка опроса. |
| F-05.7 · [Реализация](f05-contact-paths.md) · [Ревью](f05-contact-paths-review.md) | [Геометрия](../docs/ai/CONTRACTS.md#f05-contact-paths). [FlightPath](../src/SpaceFleets.BattleEngine/FlightPath.cs) адаптирует [RocketFlight](../src/SpaceFleets.BattleEngine/RocketFlight.cs) и полёт метеорита к [ContactTime](../src/SpaceFleets.BattleEngine/ContactTime.cs). Учитываются конец пути и участок неподвижности корабля после стены. | [FlightPathTests](../tests/SpaceFleets.BattleEngine.Tests/FlightPathTests.cs) (4), [ContactTimeTests](../tests/SpaceFleets.BattleEngine.Tests/ContactTimeTests.cs) (26), [CollisionResolverTests](../tests/SpaceFleets.BattleEngine.Tests/CollisionResolverTests.cs) (15), [MotionPrecisionTests](../tests/SpaceFleets.Integration.Tests/MotionPrecisionTests.cs) (13). Сохранены контрольные касания, промахи, отсечения пути и времена A1–A3. |
| F-05.8 · [Реализация](f05-meteor-flight.md) · [Ревью](f05-meteor-flight-review.md) | [Полёт](../docs/ai/CONTRACTS.md#f05-meteor-flight). [MeteorSchedule](../src/SpaceFleets.BattleEngine/MeteorSchedule.cs#L24) и [MeteorFlight](../src/SpaceFleets.BattleEngine/MeteorFlight.cs) задают парную волну и путь от старта. P2 по первому выходу закрыт в [FlightPath](../src/SpaceFleets.BattleEngine/FlightPath.cs#L23). | [MeteorSnapshotTests](../tests/SpaceFleets.Contracts.Tests/MeteorSnapshotTests.cs), [MeteorFlightTests](../tests/SpaceFleets.BattleEngine.Tests/MeteorFlightTests.cs). Для высоты 600 − 2⁻⁴⁰ выход уже на 159. При 600 на 159 достигается граница, выход на 160 с нулевой долей. Проверены положительное отклонение и соседние double. |
| F-05.9 · [Реализация](f05-meteor-contacts.md) · [Ревью](f05-meteor-contacts-review.md) | [Контакты](../docs/ai/CONTRACTS.md#f05-meteor-contacts). [CollisionResolver](../src/SpaceFleets.BattleEngine/CollisionResolver.cs#L57) располагает оба источника на общей шкале. [TickDraft](../src/SpaceFleets.BattleEngine/TickDraft.cs#L42) сохраняет попадание на границе. P3 о перестановке параметров meteors закрыт в [BattleRules](../src/SpaceFleets.BattleEngine/BattleRules.cs#L128). | [MeteorCollisionTests](../tests/SpaceFleets.BattleEngine.Tests/MeteorCollisionTests.cs), [MeteorOutcomeTests](../tests/SpaceFleets.BattleEngine.Tests/MeteorOutcomeTests.cs#L65), [MeteorProfileTests](../tests/SpaceFleets.Integration.Tests/MeteorProfileTests.cs). Проверены порядок пар, одновременные потери, рождение и выход, прямой Build с перестановкой параметров, все исходы на 1200. |
| F-05.10 · [Реализация](f05-integration.md) · [Ревью](f05-integration-review.md) | [RuleJourney](../tests/SpaceFleets.Integration.Tests/RuleJourney.cs#L34) связывает реальные сервисы. [RuleMatrixTests](../tests/SpaceFleets.Integration.Tests/RuleMatrixTests.cs), [FullRuleJourneyTests](../tests/SpaceFleets.Integration.Tests/FullRuleJourneyTests.cs), [RuleIsolationTests](../tests/SpaceFleets.Integration.Tests/RuleIsolationTests.cs) и [RuleFailureTests](../tests/SpaceFleets.Integration.Tests/RuleFailureTests.cs) добавляют 20 случаев. Два P2 и P3 закрыты. | [RuleMatrixExpected](../tests/SpaceFleets.Integration.Tests/RuleMatrixExpected.cs) и [BattleJourneyTests](../tests/SpaceFleets.Integration.Tests/BattleJourneyTests.cs#L57) задают расчётные ожидания. [RuleRecording](../tests/SpaceFleets.Integration.Tests/RuleRecording.cs) отдельно воспроизводит команды. Повторный эксперимент приведён ниже. |

### Сверка решений 1–29

| Решения | Проверенный инвариант |
|---|---|
| 1–4 | При скорости 50 и шаге 0,1 с сто шагов дают 500 единиц пути за 100 топлива. До попытки проверяется наличие единицы даже у стены. Ненулевой укороченный шаг стоит единицу. Сам поворот, запуск и огонь бесплатны. Отказ первого шага отменяет запуск, при продолжении сохраняется скорость. |
| 5–8 | Десять запусков исчерпывают запас одного корабля, одиннадцатый даёт NoMissiles. Повтор не списывает вторую ракету. Заправка боезапас не пополняет. В обоих ресурсах null означает отключённое правило, ноль — исчерпание. |
| 9–12 | После огня на положительных тиках, кратных 100, рождается пара радиуса 10. Полоса — неотрицательный остаток `(seed + 4 × (wave − 1)) mod 9` с вычислением в Int64. X слева равен ширине, умноженной на `(lane + 1) / 20`, справа берётся дополнение до ширины. На курсе 270° первый шаг вниз уже в тик рождения равен 10 до отсечения. Проверены крайние Int32 и следующие волны. |
| 13–15, 28 | Ракета поражает противника, метеорит — любую активную сторону. Между летящими телами контактов нет. Решатель пропускает уже выбывшие цели. Окно 10⁻⁹ доли шага отсчитывается от первого действительного контакта группы без цепного расширения. Два источника могут погибнуть с одной целью. Потеря цели учитывается один раз. |
| 16–22 | В центре один неподвижный заправщик с 300 единицами без восстановления. При расстоянии до 100 включительно выдаётся минимум из 30, свободного места и остатка. За пределами, при полном баке или пустом источнике изменений нет. Сначала обслуживается меньший номер корабля. При равенстве на нечётном тике первая сторона 0, на чётном — 1. Заправка возможна на ходу, после поворотов и до запуска. |
| 23–27 | Из 16 комбинаций недопустимы ровно четыре без топлива с заправкой. Сборка индивидуальна для боя, состояние передаётся адаптерами. На отказе движения после запуска сохраняются независимые поворот, выстрел и списание ракеты. Исключение до фиксации сохраняет весь предыдущий кадр. |
| 29 | [TickOutcome](../src/SpaceFleets.BattleEngine/TickOutcome.cs) считает только живые корабли после всех потерь. При одной выжившей стороне — победа, при нуле — MutualDestruction. При двух на 1200 — TickLimit. Волна на 1200 успевает повлиять на результат. Пустые баки, боезапас и присутствие заправщика исход не меняют. |

## F-05.10 · Независимость ожиданий и воспроизведение

[Первоначальный Rework](f05-integration-review.md#L9), [повторное ревью](f05-integration-review.md#f05-integration-recheck) и [контроль P3](f05-integration-review.md#f05-integration-p3) относятся к разным состояниям тестов. В `ba79ed1` ссылки на RuleMatrixExpected, RulePacket и RuleRecording опережали появление определений в Git. В прежнем отчёте зафиксированы три CS0246. Результаты первоначального рабочего дерева нельзя приписывать чистой сборке этого промежуточного коммита. В `d00230a` определения вошли в Git. В PR #48 собран полный набор без исключения файлов.

1. **P2 по матрице закрыт.** [RuleMatrixTests](../tests/SpaceFleets.Integration.Tests/RuleMatrixTests.cs#L18) перечисляет названия и флаги вручную. [RuleMatrixExpected](../tests/SpaceFleets.Integration.Tests/RuleMatrixExpected.cs#L14) строит геометрию, остатки, события и траектории из сценария. Правая сторона пытается выстрелить 11 раз наружу. Первая ракета достигает X = 1000 на тике 6, на 7 остаётся путь выхода с нулевой долей. Левая сторона просит заправку на тике 51. При seed 2 метеорит касается правой цели при Y = 330 на тике 126. Без волны запуск на 127 с X = 650 или 780 даёт попадание в X = 828 соответственно на 134 или 128. Заранее задаются победитель, причина, тик и время. Проверяются и квитанции, и вся последовательность событий, включая BattleEnded.
2. **P2 по базовому бою закрыт.** В [BattleJourneyTests](../tests/SpaceFleets.Integration.Tests/BattleJourneyTests.cs#L57) ожидаемые кадры 0–28 вычисляются по шагу и идентификаторам из входных пакетов. Тестовые функции геометрии и событий общие с матрицей, движок для расчёта ожиданий не вызывается. На тике 14 путь от X = 475 до 500 занимает весь шаг, на 28 от 825 до 828 — 3/25. Нет дополнительных ресурсов и волн. Повтор тем же движком остаётся отдельной проверкой.
3. **P3 по старту закрыт.** [RuleJourney](../tests/SpaceFleets.Integration.Tests/RuleJourney.cs#L17) сравнивает весь кадр 0 точно. [FullRuleJourneyTests](../tests/SpaceFleets.Integration.Tests/FullRuleJourneyTests.cs#L192) отклоняет обе соседние координаты X. Только на последующих шагах сравнение с расчётным кадром позволяет отличие X первого корабля на один ULP из-за проекции времени. Для сравнения двух воспроизведений этот допуск не применяется.
4. **Полный бой и изоляция.** При высоте 595 на тике 126 контакт в Y = 327,5 происходит на доле 0,75. У победителя 4 топлива и 9 ракет, у источника 270, ракета в полёте на X = 820. [RuleRecording](../tests/SpaceFleets.Integration.Tests/RuleRecording.cs#L16) сверяет сборку по MVID, повторяет 252 пакета без ботов по BattleReady с профилем, seed и управляемым временем, сравнивает ответы и 127 кадров. [RuleIsolationTests](../tests/SpaceFleets.Integration.Tests/RuleIsolationTests.cs#L17) разделяет две чередующиеся истории с одинаковыми ID приказов. Завершение первой сохраняет снимок, ресурсы и занятость участников второй. Каждая история повторяется отдельно.

### Повторная диагностика на объединённой ревизии

Получена отдельная копия `git archive --format=zip -o "$dir/input.zip" HEAD src tests Directory.Build.props global.json`. Только в этой копии перед возвратом из [MotionStep](../src/SpaceFleets.BattleEngine/MotionStep.cs#L84) менялось поле готового snapshot по переменной REVIEW510. Подмена одинаково действовала на хост и повтор. Тестовые проекты исходные. В каждом процессе выбран один режим. В таблице — число тестов, **выявивших расхождение**. Для контроля ожидается ноль.

| REVIEW510 | Условие и искажение | Из 21 | Из 144 |
|---|---|---:|---:|
| none | Контроль без искажения | 0 | 0 |
| full | Тик 125, очистить RocketPaths | 1 | 1 |
| event | Тик 77, очистить Events | 13 | 13 |
| fuel | Тик 77, увеличить запас заправщика на 1 | 8 | 9 |
| isolation | Тик 68 при активной ракете, вернуть запас 300 | 1 | 1 |
| basic | basic, тик 14, очистить RocketPaths | 2 | 6 |
| exit | Убрать из RocketPaths все пути с Exited | 12 | 16 |
| end | extended-meteors-missiles, уменьшить FinalTick на 1 и удалить BattleEnded | 1 | 1 |
| tick | Тот же профиль, только FinalTick = 125 | 1 | 1 |
| ended | Тот же профиль, только удалить BattleEnded | 1 | 1 |
| path | basic, тик 14, EndFraction = 0,5 | 2 | 2 |

Все 22 запуска совпали по числу отказов с [прежней проверкой](f05-integration-review.md#f05-integration-recheck). По TRX каждый из tick и ended поймала строка extended-meteors-missiles. Режим exit поймали все 12 разрешённых строк. В path сработали и строка basic, и самостоятельный тест Victory. Это подтверждает чувствительность к перечисленным ошибкам даже при совпадении двух прогонов. Копия и TRX находятся в `%TEMP%/audit5-0c40b3ba-06ce-4593-8112-1fae78af60ee`.

```powershell
$project='tests/SpaceFleets.Integration.Tests'
dotnet build $project -c Release -m:1
$filter='FullyQualifiedName~FullRuleJourneyTests|FullyQualifiedName~RuleMatrixTests|FullyQualifiedName~RuleFailureTests|FullyQualifiedName~RuleIsolationTests|FullyQualifiedName~BattleJourneyTests.Victory'
# Для каждой строки таблицы в распакованной диагностической копии
$env:REVIEW510=$mode
dotnet test $project -c Release --no-build --filter $filter --logger "trx;LogFileName=$mode.trx" --results-directory $dir
dotnet test $project -c Release --no-build --logger "trx;LogFileName=all-$mode.trx" --results-directory $dir
```

## Жизненный цикл и каталог событий

1. **Согласие и подготовка.** В [RuleJourney](../tests/SpaceFleets.Integration.Tests/RuleJourney.cs#L40) первая заявка предлагает альтернативу и выбранный ключ, у второй один ключ. [MatchmakingService](../src/SpaceFleets.Matchmaking/MatchmakingService.cs) формирует группу и после двух подтверждений фиксирует полный профиль в BattleCreated. [BattleInitializer](../src/SpaceFleets.BattleInit/BattleInitializer.cs) принимает тот же снимок, после подключения обоих участников готовит ботов и мир. [LocalBattle](../src/SpaceFleets.LocalHost/LocalBattle.cs#L16) проверяет поддержку, привязки и принадлежность фабрик. [BattleState](../src/SpaceFleets.BattleEngine/BattleState.cs#L55) сверяет настройки и начальные ресурсы с каноническим профилем. Снимок 0 получен без исполнения шага.
2. **Приказ и последствие.** Адресация, ID, конфликт, право управления, квота и доступность фазы проверяются на входе. Принятая квитанция не гарантирует наличия ресурса во время исполнения. [MotionStep](../src/SpaceFleets.BattleEngine/MotionStep.cs#L15) публикует отказы и выполняет Turn → Refuel → StartMove → Fire, создание волны, перемещения, контакты, потери и оценку исхода. Отказ продолжающегося хода отражает MovementRejected. «Бой продолжается» и финальные события взаимно исключаются.
3. **Фиксация и внешние вызовы.** [RuleFailureTests](../tests/SpaceFleets.Integration.Tests/RuleFailureTests.cs#L48) проверяет два исхода тика 100. Ошибка получения времени до фиксации сохраняет кадр и квитанции 99, даёт SimulationFailed без игрового результата. При ошибке наблюдателя уже зафиксированная победа сохраняется. Потерянный ответ после освобождения обоих участников даёт повтор того же уведомления о победе с ответом Duplicate. Повтор Advance не опрашивает ботов и не публикует результат заново.
4. **Завершение.** В [BattleResult](../src/SpaceFleets.Contracts/BattleResult.cs) сохраняется ключ с версией. Полная конфигурация остаётся в BattleCreated и BattleReady. [BattleHost](../src/SpaceFleets.LocalHost/BattleHost.cs) и [TerminationOutbox](../src/SpaceFleets.LocalHost/TerminationOutbox.cs) отвечают за [жизненный цикл](../docs/ai/CONTRACTS.md#f04-lifecycle) и подтверждение завершения. Запись истории и переход «Результат записан» пока за границами этого пути.

### Регрессии предыдущих этапов

| Область | Что проверено повторно |
|---|---|
| F-01 и F-02 | [RuleProfileTests](../tests/SpaceFleets.Contracts.Tests/RuleProfileTests.cs), [MatchSelectionTests](../tests/SpaceFleets.Matchmaking.Tests/MatchSelectionTests.cs), [BattleCreationTests](../tests/SpaceFleets.Matchmaking.Tests/BattleCreationTests.cs) и [TerminationTests](../tests/SpaceFleets.Integration.Tests/TerminationTests.cs). Согласие на профиль, подтверждения и создание боя, повтор доставки, освобождение только соответствующего слота. Семантика расхода ресурсов остаётся в игровом модуле. |
| F-03 | [BattleRegistrationTests](../tests/SpaceFleets.BattleInit.Tests/BattleRegistrationTests.cs), [ConnectionWindowTests](../tests/SpaceFleets.Integration.Tests/ConnectionWindowTests.cs), [CancellationTests](../tests/SpaceFleets.Integration.Tests/CancellationTests.cs), [BattleScopeOwnershipTests](../tests/SpaceFleets.BattleInit.Tests/BattleScopeOwnershipTests.cs), [BattleHandoffConcurrencyTests](../tests/SpaceFleets.BattleInit.Tests/BattleHandoffConcurrencyTests.cs). Повтор регистрации, граница времени, прерывание отправки отмен двух боёв, владение и передача. Отложенный в F-03 технический исход InitializationFailed уже учтён в F-04 и [LifecyclePreparationTests](../tests/SpaceFleets.Integration.Tests/LifecyclePreparationTests.cs). |
| F-04 A1–A3 | [MotionPrecisionTests](../tests/SpaceFleets.Integration.Tests/MotionPrecisionTests.cs), [ContactTimeTests](../tests/SpaceFleets.BattleEngine.Tests/ContactTimeTests.cs) и [CollisionTests](../tests/SpaceFleets.Integration.Tests/CollisionTests.cs) сохраняют попадание на длинной траектории, промах у конца отрезка, раздельные времена и остановку у стены. Прежняя геометрия ракеты проверена вместе с новым источником потерь. |
| F-04 A4–A5 | [BattleRulesTests](../tests/SpaceFleets.BattleEngine.Tests/BattleRulesTests.cs) и [RuleMatrixTests](../tests/SpaceFleets.Integration.Tests/RuleMatrixTests.cs#L104) не дают исполнить неподдерживаемый мир через прямой запуск. [LocalBattleTests](../tests/SpaceFleets.Integration.Tests/LocalBattleTests.cs) проверяют раздельные квитанции сторон, включая WrongBattle, WrongPlayer и EmptyOrderId. [LifecycleDeliveryTests](../tests/SpaceFleets.Integration.Tests/LifecycleDeliveryTests.cs) и [TerminationOutboxTests](../tests/SpaceFleets.LocalHost.Tests/TerminationOutboxTests.cs) проверяют повтор доставки. |

## Архитектура, лекции и SOLID

- **Ответственность и зависимости.** Подбор работает с согласием, подготовка создаёт мир, движок получает значения и фабрики, хост соединяет подсистемы. Движок не обращается к контейнеру внутри шага. [ShipMotionAdapter](../src/SpaceFleets.BattleEngine/ShipMotionAdapter.cs) и адаптеры оружия, боезапаса и источника дают командам нужные возможности. Балансы не добавлены в IMovable и IWeapon.
- **Композиция.** [LocalBattleSetup](../src/SpaceFleets.LocalHost/LocalBattleSetup.cs#L27) регистрирует типизированные ключи. [BattleScopeFactory](../src/SpaceFleets.BattleInit/BattleScopeFactory.cs) собирает Scope конкретного боя. После локальных переопределений [BattleRules](../src/SpaceFleets.BattleEngine/BattleRules.cs#L92) добавляет шаги по профилю. В [ActionPipeline](../src/SpaceFleets.BattleEngine/ActionPipeline.cs#L18) порядок задают приоритет и RuleId. Проверки идут до единственного действия, затем списания. Фабрика действия при наличии проверок вызывается отложенно. Две замены базы или два владельца одной записи отклоняются при сборке. Подстановка команд требует соблюдать смысл отказа и идентичность создаваемой ракеты.
- **Проверка расширяемости для защиты.** Сопоставить basic и профиль с топливом при одной фабрике Move. В первом случае выполняется движение. Во втором CheckFuelCommand → Move → BurnFuelCommand проверяет запас, перемещает объект и списывает за смещение. Для Fire та же схема с CheckMissilesCommand и DebitMissileCommand. Отдельно показать счётчик локальной замены в [LocalBattleTests](../tests/SpaceFleets.Integration.Tests/LocalBattleTests.cs#L322). Нулевой diff файлов [MotionCommands](../src/SpaceFleets.BattleEngine/MotionCommands.cs), [MoveCommand](../src/SpaceFleets.BattleEngine/MoveCommand.cs) и [FireCommand](../src/SpaceFleets.BattleEngine/FireCommand.cs) от `ef2d522` подтверждает сохранность TurnCommand, StartMoveCommand, MoveCommand и FireCommand.
- **Предел расширения.** Фабрики базовых команд можно переопределять извне. [ActionPipeline](../src/SpaceFleets.BattleEngine/ActionPipeline.cs#L8) и перегрузка Build с ActionPart внутренние. Для нового профильного ограничения требуется описать версию и параметры в каталоге и подключить шаги при сборке. Новый вид приказа или пары контактов потребует явной поддержки соответствующей фазы. Замены базовых команд для этого недостаточно. Публичный механизм произвольных подключаемых модулей в критерии F-05 не входил.

## Ограничения, рекомендации и расхождения

**Обязательные исправления.** Открытых нарушений критериев F-05 не найдено. Ниже перечислены известные ограничения и необязательные улучшения. Подтверждённые в прошлых ревью дефекты с воспроизведением и проверками исправлений приведены выше.

| Приоритет и характер | Условия и практический эффект | Что можно проверить при доработке |
|---|---|---|
| P3 · известная численная граница | В [ревью F-05.9](f05-meteor-contacts-review.md) поле шириной `1e160` с отступом `1e159` на тике 100 даёт переполнение в [ContactTime](../src/SpaceFleets.BattleEngine/ContactTime.cs#L59) и `ArithmeticException: Non-finite contact geometry.` Сохраняется тик 99. Это предусмотренная техническая ошибка. В этом аудите экстремальный пример повторно не запускался. | Документировать поддерживаемый диапазон. Если будет введён предел, проверить его на подготовке и прямом запуске, включая соседние допустимые значения. |
| P3 · риск доверенной настройки | При захвате общей изменяемой фабрики в configure один бой может повлиять на другой. Условие уже оговорено в [LocalBattleSetup](../src/SpaceFleets.LocalHost/LocalBattleSetup.cs#L35). Локальные подмены не входят в ForReplay. | Для демонстрации использовать отдельную фабрику на Scope. При необходимости повтора нестандартной конфигурации явно определить её идентичность и проверить повтор отдельно. |
| P3 · сравнение независимых журналов | [RuleJourney](../tests/SpaceFleets.Integration.Tests/RuleJourney.cs#L36) оставляет стандартные генераторы [MatchmakingService](../src/SpaceFleets.Matchmaking/MatchmakingService.cs#L35). У двух заново созданных боёв могут отличаться идентификаторы даже при одинаковом seed. Запись одного боя воспроизводится со своими ID. | Если понадобится побайтовое сопоставление независимых запусков, задавать генераторы как в [BattleFlow](../tests/SpaceFleets.Integration.Tests/BattleFlow.cs#L34). |
| P3 · актуальность документации | [Таблица этапов](../docs/ai/ROADMAP.md#L19) датирована 25.12 и описывает более ранний Git. Формулировки о закрытых профилях в [F-05.5](../docs/ai/CONTRACTS.md#f05-refuel-orders) относятся к промежуточному состоянию. После [F-05.9](../docs/ai/CONTRACTS.md#f05-meteor-contacts) в каталоге 12 профилей. | При следующей сверке статусов обозначить текущий срез рядом с историческим. В действующих требованиях расхождений с проверенными профилями не выявлено. |

Полное покрытие измеряемых точек дополняет независимые расчёты и опыты с подменами. Они проверяют конкретные траектории, редакцию физики и варианты отказа. Нет доказательства точности для всех вещественных входов, всех стратегий ботов или повторов между разными версиями сборки. Баланс правил в массовых играх не оценивался.

## Что согласовать на границе F-05 и F-06

| Граница | Обязательство или открытый вопрос |
|---|---|
| Объединение подсистем | Сохранить путь от двух заявок до одного результата с тем же профилем, привязками и seed. Согласовать владельца вызовов Expire, продвижения тиков, повторной доставки и освобождения сессии. Сейчас вызовы организует локальный вызывающий код. |
| Тестовые боты | Определить сценарий двух локальных участников, состав входных пакетов и доступ к ответам. [LocalBattle](../src/SpaceFleets.LocalHost/LocalBattle.cs#L19) допускает сценарных и локальных тестовых ботов. Последние квитанции хоста не являются полной историей пакетов. |
| Наблюдатель | Уточнить доставку начального кадра, порядок, повтор и пропуск снимков, реакцию на ошибку. [RuleMatrixTests](../tests/SpaceFleets.Integration.Tests/RuleMatrixTests.cs#L51) добавляет кадр 0 вручную. [BattleHost](../src/SpaceFleets.LocalHost/BattleHost.cs#L89) уведомляет при продвижении. Ошибка после фиксации не должна повторять ход. |
| История в памяти | Определить состав записи, срок хранения и учёт результата при следующем подборе. В [BattleFlow](../tests/SpaceFleets.Integration.Tests/BattleFlow.cs#L63) тестовая история возвращает ноль. Зафиксировать, требуется ли вместе с ключом сохранять полный профиль и версию движка. |
| Доставка и повторы | Разделить подтверждение снятия занятости и подтверждение записи результата. Согласовать идентичность повтора, конфликт разных итогов одного BattleId, потерю ответа и частичный успех потребителей. Повтор записи должен оставлять одну запись и один эффект при следующем подборе. |
| Технические исходы | Уточнить политику истории для отмены подключения, InitializationFailed и SimulationFailed. Уведомление о завершении освобождает игроков. При отсутствии игрового результата победа или ничья не формируются. |

Это вопросы приёмки следующей границы из дорожной карты. План F-06 и решения по новым контрактам не принимались.

## Проверки текущего среза

Windows, PowerShell, SDK 10.0.300, Microsoft.NETCore.App 10.0.8. Команды выполнялись из корня. Сборка и сбор покрытия шли последовательно. Для [CI](../.github/workflows/ci.yml) применён готовый Windows-бинарник actionlint 1.7.11 из официального релиза. SHA-256 архива проверен по опубликованной сумме до распаковки. Проверка workflow завершилась с кодом 0.

```powershell
$env:DOTNET_PROCESSOR_COUNT='2'
$env:Configuration='Release'
$env:ContinuousIntegrationBuild='true'
dotnet --version
dotnet --list-runtimes
dotnet restore SpaceFleets.slnx -p:Configuration=Release -p:ContinuousIntegrationBuild=true
dotnet format SpaceFleets.slnx --verify-no-changes --no-restore
dotnet build SpaceFleets.slnx -c Release --no-restore -p:ContinuousIntegrationBuild=true -t:Rebuild -m:1
$results=Join-Path $env:TEMP ("f05-final-"+[guid]::NewGuid())
python3 .github/scripts/check_coverage_modules.py --results $results
python3 -m unittest discover -s .github/scripts -v
& "$dst/actionlint.exe" .github/workflows/ci.yml
git diff --exit-code ef2d522 HEAD -- src/SpaceFleets.BattleEngine/MotionCommands.cs src/SpaceFleets.BattleEngine/MoveCommand.cs src/SpaceFleets.BattleEngine/FireCommand.cs
git diff --exit-code HEAD -- src tests
git diff --check
python3 .codex/hooks/harness_gate.py verify
```

Restore и проверка форматирования успешны. Release — 0 ошибок, 0 предупреждений. [Скрипт покрытия](../.github/scripts/check_coverage_modules.py) запустил все шесть тестовых проектов. **588/588**, без пропусков. Из них 144 интеграционных. В таблице приведены остальные 444 теста по проектам и объединённое покрытие всех прогонов по производственным модулям. Тесты Python — **15/15**. TRX и OpenCover сохранены в `%TEMP%/f05-final-460ba472-d727-482a-83c5-9426fb7ea715`.

| Модуль SpaceFleets | Тесты проекта | Измеряемые строки | Ветвления |
|---|---:|---:|---:|
| BattleEngine | 216 | 853/853 | 500/500 |
| BattleInit | 129 | 414/414 | 178/178 |
| Contracts | 34 | 213/213 | 178/178 |
| LocalHost | 8 | 261/261 | 94/94 |
| Matchmaking | 57 | 392/392 | 160/160 |

В каждом модуле покрыто 100% строк и 100% ветвлений. Относительно `3d522e1` сам аудит затронул три документа. Добавлен этот отчёт, дополнены [прогресс](../docs/ai/PROGRESS.md#f05-final-audit) и [журнал запросов](../docs/ai/PROMPTS.md#f05-final-audit). Удалений нет. Производственный код, тесты, контракты, принятые решения и прежние отчёты оставлены без изменений.

**Контроль документации.** `python3 .codex/hooks/harness_gate.py verify` завершился с кодом 0, повторно прошли 588/588 тестов. Обе проверки diff и `git diff --check` успешны. Git предупредил о нормализации LF в CRLF для двух журналов Windows. Проверка Python в новых фрагментах трёх документов подтвердила 178 локальных ссылок, включая 44 указателя строк и 21 ссылку на уникальные именованные якоря. Адреса 11 PR и ревизии сверены с Git. Все три файла читаются в UTF-8. Прежние записи журналов совпадают с HEAD при нормализации концов строк. Текст запроса в PROMPTS проверен целиком.
