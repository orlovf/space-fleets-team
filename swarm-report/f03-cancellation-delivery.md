# F-03. Доставка отмен при прерывании потока

Работа 22.12.2026 · Ветка `fix/f03-cancellation-delivery` · База `ff5ea24` · [Запросы](../docs/ai/PROMPTS.md#f03-cancellation-delivery)

[PR #20](https://github.com/orlovf/space-fleets-team/pull/20) · Коммит `2d5c8b1` от 22.12.2026 · Слияние `651817b` от 22.12.2026

[Файлов в PR](https://github.com/orlovf/space-fleets-team/pull/20/files) — 7 (добавлено 1, изменено 6, удалено 0).

**P2 из [аудита](f03-final-audit.md) устранён.** Проверка выполнена на Windows с .NET SDK 10.0.300.

## Воспроизведение до исправления

[Интеграционный тест](../tests/SpaceFleets.Integration.Tests/CancellationTests.cs#L95) создаёт через MatchmakingService два боя четырёх игроков с общим дедлайном. При первом Submit выделенный поток Expire ждёт сигнала о том, что Accept третьего боя вошёл в [контролируемое чтение часов](../tests/SpaceFleets.Integration.Tests/BattleFlow.cs) под монитором реестра. Третий бой нужен только для удержания монитора. Получатель вызывает Thread.CurrentThread.Interrupt() и выбрасывает InvalidOperationException до применения отмены. Синхронизация построена на сигналах с ограниченным временем ожидания.

```powershell
dotnet test tests/SpaceFleets.Integration.Tests -c Release --filter FullyQualifiedName~InterruptedFailureWithBusyRegistryPreservesBothCancellations
```

До изменения производственного кода команда вернула 1. После трёх повторов Expire оба боя были Cancelled. Проверка Assert.All сообщила `2 out of 2 items in the collection did not pass` для обоих боёв. GetParticipation вернул исходный BattleId для каждого из четырёх игроков. После исправления та же команда вернула 0.

## Причина и исправление

[CollectCancellations](../src/SpaceFleets.BattleInit/BattleInitializer.cs#L177) резервирует все отмены до начала отправки. Раньше в catch повторный захват монитора прерывался до записи RetryCancellation. Обход завершался исключением. У первой отмены терялся повтор, у остальных пропадала первая попытка.

Теперь [SendCancellation](../src/SpaceFleets.BattleInit/BattleInitializer.cs#L225) при исключении из Submit сразу записывает true в volatile-поле записи боя. На этом пути нет прерываемого ожидания. Обход продолжается. Если отложенное прерывание проявится внутри следующего Submit, его исключение обрабатывается тем же способом.

- Под монитором только один исполнитель переводит Waiting в Cancelled или забирает опубликованный повтор и сбрасывает флаг. Пока идёт Submit, фаза уже Cancelled, а флаг сброшен. Конкурентный или вложенный Expire пропускает запись.
- После выхода из Submit с ошибкой только отправитель публикует новый повтор. Обход, успевший до этой записи, может её пропустить. Следующий вызов Expire увидит флаг. Внешний вызов по-прежнему выполняется без блокировки реестра.
- Потеря подтверждения допускает повторную доставку. [MatchmakingService.Terminate](../src/SpaceFleets.Matchmaking/MatchmakingService.Battles.cs#L81) распознаёт дубликат. Тест проверяет освобождение четырёх участников, приём их новых заявок и сохранение этих заявок после обоих дубликатов. В тесте медленного получателя дополнительно вызван конкурентный Expire при удержании первой отправки. Число попыток до её завершения остаётся равным единице.

Гарантия действует в памяти текущего процесса при регулярных вызовах Expire хостом. Медленный получатель всё ещё задерживает следующие отправки своего обхода. Новых обработчиков, реестров и зависимостей нет. Контракты и InitializationFailed не затронуты.

## Проверки

```powershell
$env:Configuration='Release'
$env:ContinuousIntegrationBuild='true'
dotnet --version
dotnet restore SpaceFleets.slnx -p:Configuration=Release -p:ContinuousIntegrationBuild=true
dotnet format SpaceFleets.slnx --verify-no-changes --no-restore
dotnet build SpaceFleets.slnx --configuration Release --no-restore -p:ContinuousIntegrationBuild=true
python3 .github/scripts/check_coverage_modules.py --results "$env:TEMP/space-fleets-f03-fix-$([guid]::NewGuid())"
foreach ($i in 1..5) {
    foreach ($project in 'BattleInit','Integration') {
        dotnet test "tests/SpaceFleets.$project.Tests" -c Release --no-build | Select-String 'Пройден!|FAIL|Не пройден'
        if ($LASTEXITCODE) { exit $LASTEXITCODE }
    }
}
python3 -m unittest discover -s .github/scripts
git diff --check
python3 .codex/hooks/harness_gate.py verify
```

Restore, форматирование и Release-сборка успешны. Сборка без ошибок и предупреждений. Все 206 тестов .NET прошли без пропусков. Дополнительно пять раз успешно выполнены 126 тестов BattleInit и 19 интеграционных тестов. Пройдено 15 тестов скрипта покрытия.

| Модуль | Строки | Ветвления |
|---|---:|---:|
| BattleInit | 431/431 | 202/202 |
| Contracts | 63/63 | 60/60 |
| Matchmaking | 400/400 | 160/160 |

Штатный скрипт подтвердил 100% обоих показателей по каждому модулю.

`python3 .codex/hooks/harness_gate.py verify` завершился с кодом 0, все 206 тестов повторно прошли. `git diff --check` прошёл, Git предупредил о нормализации LF в CRLF в PROGRESS.md и PROMPTS.md. **Ship — готово к ревью.**

## Контрольное ревью

По [переписке с Codex](../docs/ai/PROMPTS.md#f03-cancellation-review) вердикт **Ship**. При контрольном запуске Release без пересборки прошли 6 тестов отмены и 33 теста подключений, очереди и переходов. Полное покрытие в этом ревью повторно не измерялось. Дата ревью отдельно не подтверждена.
