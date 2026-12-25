# Независимое ревью F-04.1 · Rework

25.12.2026. HEAD и develop совпадают на 535b3dc. Проверено рабочее дерево feature/f04-termination, включая неотслеживаемые файлы. До ревью добавлено 6, изменено 9, удалено 0. С отчётом и записью в GOTCHAS добавлено 7, изменено 10, удалено 0.

## P1 · Прерывание ожидания останавливает доставку и новые операции Matchmaking

[MatchmakingService.cs, строки 286–303](../src/SpaceFleets.Matchmaking/MatchmakingService.cs#L286) выдаёт номер до Monitor.Wait. Если Thread.Interrupt прерывает ожидание, управление выходит до try/finally. После завершения предыдущей операции servingTicket указывает на номер, который уже некому обслужить.

[TerminationOutbox.cs, строки 80–91](../src/SpaceFleets.LocalHost/TerminationOutbox.cs#L80) сохраняет ThreadInterruptedException и переходит к следующему бою. Второй Terminate навсегда ждёт своей очереди. Обход не доходит до finally, новые обходы сразу возвращаются. Участники обоих боёв остаются заняты, последующие заявки также ждут. Дефект существовал в develop. Он блокирует сквозной критерий [плана, строки 116 и 126](f04-battle-engine-plan.md#L116) о независимой доставке после исключения. [Тест с заглушкой](../tests/SpaceFleets.LocalHost.Tests/TerminationOutboxTests.cs#L103) не проходит через очередь.

Требуется обеспечить продвижение очереди при выходе ожидающего потока с сохранением порядка и времени приёма остальных операций. Пример есть в [BattleInitializer.Run](../src/SpaceFleets.BattleInit/BattleInitializer.cs#L198). Добавить тест с реальным Matchmaking. После снятия блокировки проверить завершение обхода, Applied второго боя, успешный повтор первого, освобождение четырёх мест и приём новых заявок.

## Сверка с планом и решениями 1, 25–26

- [TerminationTests](../tests/SpaceFleets.Integration.Tests/TerminationTests.cs#L13) проверяет обе причины при PreparationFailed и HandedOff. До доставки оба участия заняты, после Applied освобождены. Нет автоматического возврата в поиск, создания результата или записи истории. Технический отказ не запускает цепочку записи игрового результата из EVENTS.
- Потеря ответа после применения проверена для обеих причин. До повтора оба игрока подают заявки. Duplicate подтверждает исходное сообщение, третий обход его не отправляет. Проверяются точные идентификаторы обеих заявок. [Регрессия F-02](../tests/SpaceFleets.Matchmaking.Tests/BattleCreationTests.cs#L151) охватывает и следующий бой.
- Conflict сохраняет Victory и новые участия. NotFound не подтверждает доставку. Оба статуса видны через Get и допускают повтор. Обычный TimeoutException до применения не мешает второму бою.
- Автоматический выбор причины и интеграция с жизненным циклом относятся к F-04.9. Сбой симуляции задан вручную. Перезапуск процесса не покрывается. Покрытие строк и ветвлений повторно не измерялось.

## Проверки

Итоговая команда `python3 .codex/hooks/harness_gate.py verify` завершилась с кодом 0 при Configuration=Release. Сборка без предупреждений, 222/222 штатных теста. Для доступа к WindowsApps\python3.exe потребовался запуск вне песочницы.

SDK 10.0.402 x86. Первичный запуск с фильтром по solution завершился кодом 1 без диагностики. После последовательной сборки dotnet build SpaceFleets.slnx -c Release --no-restore -m:1 без ошибок и предупреждений выполнена отдельная проверка ниже. После удаления временного файла dotnet test SpaceFleets.slnx -c Release --no-restore -m:1 прошёл 222/222 при DOTNET_PROCESSOR_COUNT=2. git diff --check develop прошёл с предупреждениями LF/CRLF.

Для воспроизведения сохранить код в tests/SpaceFleets.Integration.Tests/ReviewProbe.cs и запустить в отдельном тестовом процессе.

```powershell
dotnet test tests/SpaceFleets.Integration.Tests -c Release --no-restore -m:1 --filter "FullyQualifiedName~ReviewProbe|FullyQualifiedName~Termination"
```

Прошли 8 штатных сценариев. ReviewProbe.InterruptedQueue упал на строке 39 с сообщением «Second termination blocked after interrupted wait». Перед проверкой Join подтверждены исключение первой доставки и завершение блокировавшего перехода.

```csharp
using SpaceFleets.Matchmaking;
using System;
using System.Threading;
using SpaceFleets.Contracts;
using SpaceFleets.LocalHost;
using Xunit;
namespace SpaceFleets.Integration.Tests;
public class ReviewProbe : IMatchHistory
{
    private readonly ManualResetEventSlim entered = new(), release = new();
    public int CountCompletedBattles(PlayerId a, PlayerId b)
    {
        entered.Set();
        release.Wait(15000);
        return 0;
    }
    [Fact]
    public void InterruptedQueue()
    {
        var f = new BattleFlow();
        var a = f.CreateBattle();
        var b = f.CreateBattle(3);
        var m = f.Matchmaking;
        m.SubmitApplication(f.NewRequest(5));
        m.SubmitApplication(f.NewRequest(6));
        var blocker = new Thread(() => m.TryMatch(this)) { IsBackground = true };
        blocker.Start();
        Assert.True(entered.Wait(5000));
        var box = new TerminationOutbox(m);
        box.Record(new(a.BattleId, BattleEndReason.InitializationFailed));
        box.Record(new(b.BattleId, BattleEndReason.SimulationFailed));
        var worker = new Thread(box.DeliverPending) { IsBackground = true };
        worker.Start();
        Assert.True(SpinWait.SpinUntil(() => worker.ThreadState.HasFlag(ThreadState.WaitSleepJoin), 5000));
        worker.Interrupt();
        Assert.True(SpinWait.SpinUntil(() => box.Get(a.BattleId)?.Error is ThreadInterruptedException || box.Get(b.BattleId)?.Error is ThreadInterruptedException, 5000));
        release.Set();
        Assert.True(blocker.Join(5000));
        Assert.True(worker.Join(2000), "Second termination blocked after interrupted wait");
    }
}
```

## 25.12.2026 · Исправление единственного P1

Первоначальный вердикт Rework и результаты выше сохранены. По [запросу](../docs/ai/PROMPTS.md) сначала добавлен постоянный [InterruptedTerminationDoesNotBlockTheNextBattleOrRetry](../tests/SpaceFleets.Integration.Tests/TerminationTests.cs#L120). В отличие от диагностической пробы он проверяет восстановление работы после прерывания и освобождает блокирующий переход в finally.

Windows, SDK 10.0.402 x86, DOTNET_PROCESSOR_COUNT=2, Configuration=Release. Одну и ту же команду выполнили до изменения Matchmaking и после него.

```powershell
dotnet test tests/SpaceFleets.Integration.Tests -c Release --no-restore -m:1 --filter "FullyQualifiedName~InterruptedTermination"
```

До исправления тест упал на строке 160 через 11 секунд с сообщением «Second termination blocked after interrupted wait.». После исправления прошёл за 1 секунду. Первый вызов Terminate прервался в ожидании, второй получил Applied после разблокировки TryMatch. Только участники прерванного боя оставались заняты. Повтор завершил этот бой со второй попытки. Все четыре участника смогли подать новые заявки.

Причиной был пропущенный номер очереди при выходе из Monitor.Wait до входа в try. В [MatchmakingService.Run](../src/SpaceFleets.Matchmaking/MatchmakingService.cs#L277) время приёма и место в очереди закрепляются под ingress. Ожидание предшественника перенесено в try. В finally каждый вызов завершает собственную задачу даже при прерывании. Если предшественник ещё работает, Task.WhenAll сохраняет зависимость от него для следующих операций. Переходы по-прежнему выполняются последовательно под state. LocalHost, правила завершения и игровой цикл при исправлении не менялись.

Повторное независимое статическое ревью исправления и теста прошло без замечаний. Итоговый объём относительно develop (535b3dc) с учётом неотслеживаемых файлов и документации составляет 7 добавленных, 11 изменённых, 0 удалённых файлов.

### Повторные проверки

```powershell
$env:Path="C:\Program Files (x86)\dotnet;$env:Path"
$env:DOTNET_PROCESSOR_COUNT='2'
$env:Configuration='Release'
dotnet format SpaceFleets.slnx --verify-no-changes --no-restore
$env:ContinuousIntegrationBuild='true'
dotnet build SpaceFleets.slnx -c Release --no-restore --no-incremental -p:ContinuousIntegrationBuild=true
python3 .github/scripts/check_coverage_modules.py --results "$env:TEMP/space-fleets-p1-$([guid]::NewGuid())"
```

Форматирование прошло после предоставления доступа к именованному каналу BuildHost. В первом замере после инкрементальной сборки прошли 26 тестов Integration.Tests, но скрипт остановился с «no production modules reported». Для повторного замера выполнена полная пересборка и использован новый каталог.

Повторный замер в `space-fleets-p1-28781900-ab59-446f-8e87-a5b6536de7e1` прошёл. Сборка без предупреждений и ошибок. Прошли 223 теста Release. Измеряемые строки и ветвления покрыты полностью во всех четырёх модулях. В Matchmaking это 399/399 строк и 160/160 ветвлений.

Финальные `git diff --check develop` и `python3 .codex/hooks/harness_gate.py verify` прошли. Git предупредил о нормализации LF в CRLF в трёх документах. Повторно успешны 223/223 теста.

**Итог повторного ревью — Ship.** P1 устранён, F-04.1 готова к человеческому ревью.
