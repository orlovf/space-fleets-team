# F-04.7 · Исход игрового тика

26.12.2026 · `feature/f04-outcome` · [План](f04-battle-engine-plan.md) · [Решения 13 и 23–26](../docs/ai/DECISIONS.md) · [Контракт](../docs/ai/CONTRACTS.md#f04-outcome)

База сравнения — `origin/develop` и исходный HEAD `fc90f91` (PR №29). С учётом этого отчёта добавлено 4 файла, изменено 13, удалено 0.

## Исход после всех потерь

[MotionStep](../src/SpaceFleets.BattleEngine/MotionStep.cs) заканчивает перемещение, разрешает все группы контактов и отбирает оставшиеся ракеты. Затем [TickOutcome](../src/SpaceFleets.BattleEngine/TickOutcome.cs) за один проход по кораблям отмечает флотилии с хотя бы одним активным кораблём. Лимит из проверенного профиля v1 применяется только при двух выживших флотилиях. Ракеты в полёте не продлевают бой.

| Живые флотилии | Шаги 1–1199 | Шаг 1200 после действий и потерь |
|---|---|---|
| 0 | Draw / MutualDestruction, проверено на 1, 28 и 1199 | Draw / MutualDestruction |
| 1 | Victory / Elimination с FleetId выжившей, проверено на 2, 28 и 1199 | Victory / Elimination с FleetId выжившей |
| 2 | Active, BattleContinues, без результата, включая 1199 | Draw / TickLimit |

Тик 0 сохраняет исходный мир, статус Active и пустой список событий. На каждом исполняемом тике после ObjectsMoved и всех ObjectsDestroyed идёт одно событие исхода. При продолжении это BattleContinues. При победе WinnerDetermined содержит WinnerFleetId и ResultReason. При ничьей Draw содержит ResultReason без победителя. В обоих случаях список завершает BattleEnded.

## Что фиксируется один раз

[BattleSnapshot](../src/SpaceFleets.Contracts/BattleSnapshot.cs) хранит неизменяемые упорядоченные массивы кораблей, ракет, путей и событий. Статус выводится из наличия результата. [BattleResult](../src/SpaceFleets.Contracts/BattleResult.cs) содержит BattleId, участников с флотилиями в исходном порядке, ключ и версию профиля, номер финального тика, исход, причину, FleetId победителя при победе и CompletedAt. Сравнение снимков и результатов учитывает содержимое коллекций.

[BattleState](../src/SpaceFleets.BattleEngine/BattleState.cs) работает с одним последовательным владельцем. Хост может передать TimeProvider и получателя onCompleted. Часы читаются один раз при подготовке финального результата. По умолчанию используется TimeProvider.System. Для точного сравнения повторных прогонов в тесте использованы одинаковые часы.

До внешнего уведомления движок закрывает OrderInbox, очищает журнал и фиксирует состояние вместе со снимком. Свойство BattleState.Result возвращает тот же объект, что и CurrentSnapshot.Result. Получатель вызывается синхронно один раз после фиксации. При вложенном вызове Advance возвращается ошибка Busy. Повтор финального номера после выхода из шага возвращает тот же снимок, без повторного чтения часов и уведомления. Другой номер, включая 1201, и открытие следующего пакета отклоняются. Старые и новые приказы получают Closed.

Если часы выбрасывают исключение до фиксации, сохраняется предыдущий целый шаг, приём закрывается и результат отсутствует. Исключение получателя после фиксации передаётся вызывающему коду. Итог остаётся доступен, повтор доставки через Advance исключён. При подключении хоста важно учитывать уже зафиксированный результат при обработке ошибки.

## Проверенные сценарии

- [OutcomeTests](../tests/SpaceFleets.BattleEngine.Tests/OutcomeTests.cs) проверяют обе стороны в роли победителя, однократное уведомление, повторный вход, ошибки до и после фиксации, неизменность старых снимков и равенство независимых прогонов. При встречных выстрелах и запуске одного корабля его потеря происходит на доле 23/30, потеря второго — на 23/25. Проверена ничья при разных временах на шагах 1, 1199 и 1200.
- [CollisionTests](../tests/SpaceFleets.Integration.Tests/CollisionTests.cs) используют мир F-03. Встречные и одиночные выстрелы на 1, 1172 и 1173 дают попадания на 28, 1199 и 1200. При выстреле на 1174 до контакта остаётся 3 единицы. В финальном снимке ракета находится на X = 825, дальнейшего движения нет.
- При потере одного корабля из трёх бой продолжается, бывший участник столкновения получает InactiveShip при попытке стрелять. Для прежних проверок движения и независимости ракеты от выбывшего стрелка использованы составы с дополнительным живым кораблём. Проверка попадания в момент выхода теперь подтверждает запрет следующего шага после победы.
- Независимое статическое ревью кода и тестов дало **Ship** без замечаний. Реальная привязка ботов, закрытие сессии, освобождение участников и доставка в Matchmaking запланированы в F-04.8–9. История и рейтинг вне текущей задачи.

## Воспроизведение

PowerShell из корня проекта, SDK .NET 10.0.402 (x86).

```powershell
$env:Path="C:\Program Files (x86)\dotnet;$env:Path"
$env:DOTNET_PROCESSOR_COUNT="2"
$env:Configuration="Release"
$env:ContinuousIntegrationBuild="true"
dotnet --version
dotnet restore SpaceFleets.slnx -p:Configuration=Release -p:ContinuousIntegrationBuild=true
dotnet test tests/SpaceFleets.BattleEngine.Tests -c Release --no-restore --filter FullyQualifiedName~OutcomeTests
dotnet test tests/SpaceFleets.Integration.Tests -c Release --no-restore --filter FullyQualifiedName~CollisionTests
dotnet build SpaceFleets.slnx -c Release --no-restore -p:ContinuousIntegrationBuild=true
dotnet format SpaceFleets.slnx --verify-no-changes --no-restore
python3 -m unittest discover -s .github/scripts
$results="$env:TEMP/space-fleets-f04-outcome-$([guid]::NewGuid())"
python3 .github/scripts/check_coverage_modules.py --results $results
git diff --check origin/develop
git status --short --untracked-files=all
$env:DOTNET_PROCESSOR_COUNT="1"
$env:MSBUILDDISABLENODEREUSE="1"
python3 .codex/hooks/harness_gate.py verify
```

## Итоговые проверки

Профильные проверки прошли 9/9 в BattleEngine и 10/10 в интеграционном проекте. Сборка Release завершилась без ошибок и предупреждений, форматирование прошло. Пройдены 15 тестов скрипта покрытия и 364 из 364 тестов .NET, на 11 больше базовых 353. В каталоге `space-fleets-f04-outcome-ad475cdc-d8f7-41fe-9cd5-0a97a7fe67ec` получено 100% покрытия измеряемых строк и ветвлений всех пяти производственных модулей.

| Проект | Тесты | Строки | Ветвления |
|---|---:|---:|---:|
| BattleEngine | 122 | 500/500 | 324/324 |
| BattleInit | 126 | 428/428 | 202/202 |
| Contracts | 6 | 123/123 | 98/98 |
| Integration.Tests | 45 | — | — |
| LocalHost | 8 | 49/49 | 18/18 |
| Matchmaking | 57 | 399/399 | 160/160 |

`git diff --check origin/develop` и `python3 .codex/hooks/harness_gate.py verify` прошли. Харнесс повторно выполнил 364 теста Release, записал результат для рабочего дерева и вернул код 0.

**Ship — готово к человеческому ревью в границах F-04.7.**
