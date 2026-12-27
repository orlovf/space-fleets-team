# F-04 · Профиль исполнения и диагностика приказов

27.12.2026 · Ветка `fix/f04-profile-and-diagnostics`, исходный HEAD и база `develop` — `682fa96`. По сравнению с базой добавлен этот отчёт, изменены 13 файлов, удалено 0. Исходные выводы [итогового аудита](f04-final-audit.md#L65) сохранены. Изменения ограничены A4 и A5.

## Сначала воспроизведение

До правок производственного кода все семь новых случаев завершились с ошибкой. Проверки выполнены на Windows с SDK .NET 10.0.402 (x86), конфигурация Release. Команда — `dotnet test tests/SpaceFleets.Integration.Tests -c Release --no-restore -m:1 --filter "FullyQualifiedName~UnsupportedProfile|FullyQualifiedName~HostReceipt"`.

- **A4.** В пяти сценариях открытие тика, подача StartMove и шесть шагов завершились без ожидаемого NotSupportedException. Проверены basic v1 с fuel и без него, basic v2 с fuel, basic v3 и неизвестное имя профиля. Шестой случай подтвердил обход через Advance(1) без явного открытия тика при переданной фабрике команд. В исходном примере аудита корабль проходил до X = 180, сохраняя Fuel = 5.
- **A5.** Первый бот подал три неверно адресованных приказа. Второй на завершающем шаге законно выстрелил с тем же OrderId, который первый использовал с чужим PlayerId. Бой штатно завершился, оба бота освобождены, но получить PlayerReceipts было невозможно. Для запуска на старой версии тест временно искал метод GetReceipts через отражение. Проверка типа полученного значения упала на null. После появления API тест обращается к нему напрямую.

## A4 · Отказ до изменения состояния

Проверка RuleProfile.IsCompleteForV1 определяла корректность данных. Ограничение исполняемого профиля существовало только при запуске через LocalHost. Для прямого запуска и повтора теперь используется тот же образец [MotionCommands.BasicProfile](../src/SpaceFleets.BattleEngine/MotionCommands.cs), что и для [LocalBattleSetup.Basic](../src/SpaceFleets.LocalHost/LocalBattleSetup.cs). Сравнение учитывает имя, версию, число флотилий, лимит и полное содержимое правил.

[OrderInbox.OpenTick](../src/SpaceFleets.BattleEngine/OrderInbox.cs#L31) проверяет профиль до изменения номера и открытия приёма. Прямой Advance без приказов приходит туда же через TakeForStep. При отказе доступен тот же снимок 0 с исходными ресурсами, приём закрыт, результата нет. Повтор отклоняется тем же способом. [Постоянные регрессии](../tests/SpaceFleets.Integration.Tests/BattleReadyTests.cs) проверяют точное место отказа и сохранность состояния.

Общая заготовка модульных тестов переведена с basic v1 без правил на исполняемый basic v2. При первом полном прогоне выявлена жёсткая привязка теста сравнения BattleResult к версии 2. Сравнение с копией теперь изменяет версию на единицу относительно исходной. Повторный запуск ReplayingTheSameInputsAndClockProducesEqualSnapshotsAndResults успешен.

## A5 · Квитанции доверенного отправителя

[BattleHost.GetReceipts(id, tick, sender)](../src/SpaceFleets.LocalHost/BattleHost.cs#L50) возвращает PlayerReceipts последнего зафиксированного тика одной стороны. Хост сохраняет данные LocalBattle.LastReceipts сразу после успешного Advance до очистки, доставки и вызова наблюдателя. Ключ определяется реальным боем и BotBinding. Поля отклонённого приказа остаются диагностическими данными. Идентификаторы из пакета не выбирают адресата квитанции.

- [LocalBattleTests](../tests/SpaceFleets.Integration.Tests/LocalBattleTests.cs) проверяют WrongBattle, WrongPlayer, EmptyOrderId, пустой пакет второй стороны, её законный выстрел, отсутствие событий адресации в снимках, повтор обоих шагов, однократное освобождение и GetParticipation обоих игроков.
- [LifecycleFailureTests](../tests/SpaceFleets.Integration.Tests/LifecycleFailureTests.cs) подтверждают доступность квитанций при очистке и наблюдении. При сбое бота или команды на втором шаге остаются квитанции первого. Частичный пакет не опубликован.
- Запрос чужого для боя отправителя, другого боя или номера тика возвращает null. При пустом пакете известного участника возвращается запись с пустым массивом. Повтор возвращает те же данные. Хост держит только последнюю запись для каждой пары боя и игрока до конца жизни экземпляра. Данные не содержат ссылок на сессию, ботов или Scope. Полная история и сохранение на диск не входят в контракт.

API предназначен для владельца хоста. Бот получает только игровой снимок. Ссылки между проектами, Contracts, интерфейсы ботов и алгоритм выполнения команд не менялись. Правила F-05 не добавлялись.

## Проверки

```powershell
$env:Path="C:\Program Files (x86)\dotnet;$env:Path"
$env:DOTNET_PROCESSOR_COUNT='2'
$env:Configuration='Release'
$env:ContinuousIntegrationBuild='true'
dotnet test tests/SpaceFleets.Integration.Tests -c Release --no-restore -m:1 --filter "FullyQualifiedName~UnsupportedProfile|FullyQualifiedName~HostReceipt"
dotnet build SpaceFleets.slnx -c Release --no-restore -m:1
dotnet test tests/SpaceFleets.Integration.Tests -c Release --no-build --filter "FullyQualifiedName~BattleReadyTests|FullyQualifiedName~LocalBattle|FullyQualifiedName~Lifecycle|FullyQualifiedName~BattleJourney|FullyQualifiedName~OrderIntake"
dotnet test tests/SpaceFleets.BattleEngine.Tests -c Release --no-build --filter FullyQualifiedName~ReplayingTheSameInputsAndClockProducesEqualSnapshotsAndResults
dotnet format SpaceFleets.slnx --verify-no-changes --no-restore
python3 -m unittest discover -s .github/scripts
$results=Join-Path $env:TEMP ("f04-profile-and-diagnostics-"+[guid]::NewGuid())
python3 .github/scripts/check_coverage_modules.py --results $results
git diff --check develop
python3 .codex/hooks/harness_gate.py verify
```

Повтор семи регрессий прошёл 7/7. Тематический набор интеграционных проверок прошёл 39/39, тесты Python — 15/15. Release-сборка без предупреждений и ошибок. Независимое статическое ревью исправлений не выявило замечаний.

Форматирование успешно. Повторный OpenCover подтвердил 100% измеряемых строк и ветвлений. BattleEngine — 542/542 и 354/354, BattleInit — 428/428 и 202/202, Contracts — 123/123 и 98/98, LocalHost — 234/234 и 84/84, Matchmaking — 399/399 и 160/160. Каталог TRX и OpenCover — `%TEMP%\f04-profile-and-diagnostics-4d624ebe-58c4-4fdc-8aeb-ad2304f43057`.

`git diff --check develop` прошёл с уведомлениями о нормализации LF в CRLF для трёх файлов документации. `python3 .codex/hooks/harness_gate.py verify` завершился с кодом 0. Пройдены 431/431 тест .NET, включая 100/100 интеграционных, пропусков нет.

**Ship для A4 и A5.** Исправления готовы к человеческому ревью. Повторный итоговый аудит всего F-04 в объём работы не входил.
