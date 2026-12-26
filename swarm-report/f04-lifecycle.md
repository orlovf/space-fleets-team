# F-04.9 · Жизненный цикл боя

Ветка `feature/f04-lifecycle`, база `origin/develop` на `324c052` после PR №31. Основание — [план F-04](f04-battle-engine-plan.md) и [решения проекта](../docs/ai/DECISIONS.md). Контракт описан в [CONTRACTS.md](../docs/ai/CONTRACTS.md#f04-lifecycle).

## Владение и завершение

[BattleHost](../src/SpaceFleets.LocalHost/BattleHost.cs) управляет несколькими боями последовательно. `PrepareAndStart(id)` использует передачу сессии из F-03 через `LocalBattle`. Хост принимает только фазу Preparing. Попытка повторного старта, ожидание подключения или уже занятый Scope не дают права освободить чужую сессию.

| Путь | Кто завершает | Что можно прочитать после завершения |
| --- | --- | --- |
| Истёк срок подключения | BattleInit через Expire отправляет ConnectionCancelled | Снимка 0 нет. Хост не дублирует уведомление и запись завершения. |
| Подготовка отклонена или завершилась исключением с PreparationFailed | Хост фиксирует InitializationFailed после отката F-03 | Нет снимка и игрового результата. При отказе возвращается false, исходное исключение сохраняется и передаётся вызывающему коду. |
| Ошибка бота или команды во время шага | Хост фиксирует SimulationFailed | Доступны исходная ошибка и последний целый снимок, включая тик 0. Игрового результата нет. Исключение передаётся вызывающему коду. |
| Победа или ничья | Движок определяет исход, хост передаёт Victory или Draw | Доступны неизменяемые BattleSnapshot и BattleResult. Снимок сохраняет различие между взаимным уничтожением и лимитом тиков. |

`Advance(id, expectedTick)` возвращает тот же снимок при повторе последнего положительного тика, включая финальный. Пропуск тика и попытка продолжить завершённый бой отклоняются. Повторный вход в изменяющие операции из внешних вызовов даёт `Busy`. Запросы состояния доступны при очистке и доставке.

1. Хост убирает бой из активных, сохраняет BattleCompletion по BattleId вне IoC Scope и регистрирует BattleTermination в TerminationOutbox из F-04.1.
2. Единственный вызов LocalBattle.Dispose закрывает приём приказов до очистки ботов и освобождает ресурсы сессии. Ошибки очистки сохраняются отдельно в CleanupError. Причина завершения и исходная ошибка сохраняются.
3. Хост сразу пробует доставить ожидающие уведомления. Applied и Duplicate подтверждают доставку. При отсутствии подтверждения сохраняются исходное сообщение и сведения о попытке. GetDelivery позволяет проверить состояние после очистки.
4. Наблюдатель получает каждый новый успешный снимок один раз. Для финального тика он вызывается после попытки доставки. Его исключение доступно через GetObserverError и не меняет исход.

## Проверка с настоящим Matchmaking

- [LifecyclePreparationTests](../tests/SpaceFleets.Integration.Tests/LifecyclePreparationTests.cs) проверяют границу срока подключения, повтор отмены, неподдерживаемый профиль, исключение подготовки границы владения и ничью на тике 1200.
- [LifecycleDeliveryTests](../tests/SpaceFleets.Integration.Tests/LifecycleDeliveryTests.cs) проверяют победу и взаимное уничтожение на тике 28 при сбое до применения и потере ответа после применения. Повтор отправляет тот же объект после очистки. В первом случае ожидается Applied, во втором Duplicate. Новые заявки остаются в силе.
- [LifecycleFailureTests](../tests/SpaceFleets.Integration.Tests/LifecycleFailureTests.cs) проверяют сбой на первом и последующем шагах, отказ отдельного приказа, независимость боёв, повторный вход, ошибки обоих ботов при очистке и сбой наблюдателя.

Освобождение проверено по состоянию обеих сторон. После применения уведомления GetParticipation возвращает null для каждого участника, а две новые SubmitApplication получают Applied. При потере ответа проверено, что повтор старого сообщения не освобождает новые места.

## Ревью

Независимое ревью выявило P2. Если проверка срока подключения бросала исключение, очередь уже завершённых боёв пропускала повторную доставку. До исправления тест `ExpiryClockFailureCannotBlockPendingRelease` падал в Debug на строке 34 LifecycleDeliveryTests.cs с `Assert.Equal() Failure: Values differ`, Expected 2, Actual 1. Теперь DeliverPending вызывает доставку в finally и сохраняет исключение Expire для вызывающего кода. Тест прошёл 1/1. Вторая попытка дала Applied, третьей отправки нет. Повторное ревью закрыло P2.

## Границы

Владелец вызывает `BattleHost.DeliverPending()` регулярно, включая периоды без новых игр. Фонового планировщика нет. Снимки, результаты и очередь живут в памяти хоста и не переживают перезапуск процесса. Для управления принятой сессией нужно выполнять шаги через хост. Постоянная история и рейтинг остаются за пределами F-04.9.

## Воспроизведение

```powershell
$env:Path="C:\Program Files (x86)\dotnet;$env:Path"
$env:DOTNET_PROCESSOR_COUNT="2"
$env:Configuration="Release"
$env:ContinuousIntegrationBuild="true"
dotnet --version
dotnet restore SpaceFleets.slnx -p:Configuration=Release -p:ContinuousIntegrationBuild=true
dotnet test tests/SpaceFleets.Integration.Tests -c Debug --no-restore --filter FullyQualifiedName~ExpiryClockFailureCannotBlockPendingRelease
dotnet test tests/SpaceFleets.Integration.Tests -c Release --no-restore --filter FullyQualifiedName~Lifecycle
dotnet build SpaceFleets.slnx -c Release --no-restore -p:ContinuousIntegrationBuild=true
dotnet format SpaceFleets.slnx --verify-no-changes --no-restore
python3 -m unittest discover -s .github/scripts
$results="$env:TEMP/space-fleets-f04-lifecycle-$([guid]::NewGuid())"
python3 .github/scripts/check_coverage_modules.py --results $results
git diff --check origin/develop
git status --short --untracked-files=all
$env:DOTNET_PROCESSOR_COUNT="1"
$env:MSBUILDDISABLENODEREUSE="1"
python3 .codex/hooks/harness_gate.py verify
```

## Результаты

.NET SDK 10.0.402 (x86). Сборка Release завершилась без ошибок и предупреждений, проверка формата прошла. Прошли 14/14 сценариев Lifecycle, 15/15 тестов Python и полный набор из 389/389 тестов .NET без пропусков. Целевые 14 входят в эти 389. Интеграционный проект дал 70 тестов, остальные 319 распределены по пяти проектам ниже.

| Модуль | Модульные тесты | Покрытые строки | Покрытые ветви |
| --- | ---: | ---: | ---: |
| BattleEngine | 122 | 500/500 | 324/324 |
| BattleInit | 126 | 428/428 | 202/202 |
| Contracts | 6 | 123/123 | 98/98 |
| LocalHost | 8 | 230/230 | 78/78 |
| Matchmaking | 57 | 399/399 | 160/160 |

Временный каталог TRX и OpenCover — `%TEMP%\space-fleets-f04-lifecycle-5f8152c0-156a-40f0-8495-30ac3d8c9077`. Относительно базы добавлены BattleHost, три файла тестов и отчёт. Обновлены индекс памяти, CONTRACTS, GOTCHAS, PROMPTS и PROGRESS.

Проверки `git diff --check origin/develop` и `python3 .codex/hooks/harness_gate.py verify` завершились с кодом 0. Итоговое сообщение — `Verification recorded for this Git worktree.`

**Ship — готово к человеческому ревью в границах F-04.9.**
