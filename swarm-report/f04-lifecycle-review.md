# F-04.9 · Независимое ревью жизненного цикла боя · 26.12.2026

**Ship с замечанием P3 по покрытию.** Подтверждённых ошибок исполнения нет. Независимый статический разбор harness_reviewer дал тот же вывод. Готово к человеческому ревью.

База — develop и HEAD feature/f04-lifecycle на 324c052. Проверены `git diff develop` и новые файлы из `git ls-files -o --exclude-standard`. До ревью добавлено 5 файлов, изменено 5, удалено 0. Этот отчёт добавляет ещё один файл. Основание — [план, пункт 9](f04-battle-engine-plan.md#L134), [контракт](../docs/ai/CONTRACTS.md#f04-lifecycle), решения F-04 № 1 и 25–26.

## P3 · Повторный вход из GetOrders до фиксации шага

[LifecycleFailureTests.cs, строки 126–166](../tests/SpaceFleets.Integration.Tests/LifecycleFailureTests.cs#L126) проверяет Busy при очистке, доставке и уведомлении после фиксации исхода. Проверка F-04.8 вызывает LocalBattle напрямую. В постоянном наборе отсутствует вызов BattleHost из бота во время [game.Advance](../src/SpaceFleets.LocalHost/BattleHost.cs#L99). Если защита хоста начнёт действовать только после опроса, вложенный вызов может попасть в обработчик сбоя симуляции и преждевременно завершить бой.

Закрепить интеграционным тестом вызовы Advance для текущего и предыдущего номера, PrepareAndStart и DeliverPending из GetOrders. При перехваченном Busy ожидаются один опрос каждой стороны, один новый снимок и отсутствие ложного SimulationFailed. Временная проверка ниже прошла. Если бот выпускает исключение наружу, это уже необработанный сбой бота. В таком случае сохранён предыдущий целый шаг и зафиксирован SimulationFailed.

## Завершение и освобождение

| Путь | Проверенное поведение |
| --- | --- |
| ConnectionCancelled | На дедлайне BattleInit повторяет неудачную отправку при следующем обходе. У хоста нет снимка, ботов и второй записи доставки. |
| InitializationFailed | Отказ и исключение при PreparationFailed освобождают обоих участников без игрового результата. Повторный запуск переданного боя не освобождает его слоты. |
| SimulationFailed | Исключение бота или команды сохраняет снимок 0 либо последний успешный шаг. Исходная ошибка и сбой очистки доступны отдельно. |
| Victory и Draw | Проверены победа, взаимное уничтожение и лимит 1200. Повтор финального шага возвращает тот же снимок без повторной публикации. |

[Finish](../src/SpaceFleets.LocalHost/BattleHost.cs#L129) удаляет активную сессию, сохраняет завершение и регистрирует уведомление до Dispose. В дополнительных пробах оба Dispose бросали исключение после закрытия допуска. Каждый вызван один раз. Обе ошибки сохранены. Ошибка наблюдателя на промежуточном и финальном шагах не изменила исход. [DeliverPending](../src/SpaceFleets.LocalHost/BattleHost.cs#L150) обходит очередь даже при исключении Expire.

Постоянные [проверки подготовки](../tests/SpaceFleets.Integration.Tests/LifecyclePreparationTests.cs), [сбоев](../tests/SpaceFleets.Integration.Tests/LifecycleFailureTests.cs) и [доставки](../tests/SpaceFleets.Integration.Tests/LifecycleDeliveryTests.cs) проверяют обе стороны через GetParticipation и повторную подачу. В трёх дополнительных пробах для Victory, Draw и SimulationFailed адаптер последовательно моделировал Conflict и NotFound. Оба участия оставались заняты. Затем реальный Terminate применил исход, а адаптер имитировал потерю ответа. GetParticipation вернул null для обоих игроков, обе новые заявки получили Applied. Повтор того же объекта BattleTermination вернул Duplicate. Идентификаторы обеих новых заявок сохранились. Пятый обход не вызвал доставку. Запись завершения осталась той же.

## Проверки и границы

- `dotnet test tests/SpaceFleets.Integration.Tests -c Release --no-restore -m:1 --filter "FullyQualifiedName~Lifecycle"` — 17/17, включая 14 постоянных и 3 временных сценария.
- `git diff --check develop` прошёл с уведомлениями о нормализации LF в CRLF для PROGRESS.md и PROMPTS.md.
- `python3 .codex/hooks/harness_gate.py verify` — код 0. Сборка Release без предупреждений и ошибок, 389/389 постоянных тестов .NET без пропусков.

Проверен один последовательный владелец, повторная доставка в памяти процесса. Конкурентный доступ и восстановление после перезапуска вне контракта. Покрытие отдельно не измерялось.

<details>
<summary>Временный файл tests/SpaceFleets.Integration.Tests/LifecycleReviewProbe.cs для воспроизведения, удалён после запуска</summary>

```csharp
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using SpaceFleets.BattleInit;
using SpaceFleets.Contracts;
using SpaceFleets.LocalHost;
using SpaceFleets.Matchmaking;
using Xunit;
namespace SpaceFleets.Integration.Tests;
public class LifecycleReviewProbe
{
    private sealed class Bot(Action<BattleSnapshot> poll,bool fire) : IScenarioBot
    {
        private BotContext c=null!;
        public int Disposals;
        public void Bind(BotContext context)=>c=context;
        public ImmutableArray<ShipOrder> GetOrders(BattleSnapshot previous)
        {
            poll(previous);
            if(!fire || previous.Tick==0) return [];
            return [new ShipOrder(c.BattleId,c.PlayerId,c.FleetId,new ShipId(c.FleetId,1),
                Guid.NewGuid(),previous.Tick+1,new Fire())];
        }
        public void Dispose()
        {
            Disposals++;
            Assert.Equal(OrderRejection.Closed,c.ProbeOrder(c.FleetId));
            throw new ApplicationException("cleanup");
        }
    }
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Combined(int mode)
    {
        var f=new BattleFlow();
        f.Initializer.SetupOptions=new BattleSetupOptions(Width:345,ShipsPerFleet:1);
        var b=f.CreateBattle(limited:false); var id=b.BattleId;
        f.Deliver(b); f.ConnectBoth(b);
        BattleHost host=null!;
        int polls=0,seen=0;
        var observerError=new ApplicationException("observer");
        void Poll(BattleSnapshot s)
        {
            polls++;
            Assert.Same(s,host.GetSnapshot(id));
            Assert.Null(host.GetCompletion(id));
            Assert.Equal("Busy",Assert.Throws<InvalidOperationException>(()=>host.Advance(id,s.Tick+1)).Message);
            Assert.Equal("Busy",Assert.Throws<InvalidOperationException>(()=>host.Advance(id,s.Tick)).Message);
            Assert.Equal("Busy",Assert.Throws<InvalidOperationException>(()=>host.PrepareAndStart(id)).Message);
            Assert.Equal("Busy",Assert.Throws<InvalidOperationException>(host.DeliverPending).Message);
        }
        var a=new Bot(Poll,true);
        var z=new Bot(s=>{Poll(s); if(mode==2 && s.Tick==1) host.DeliverPending();},mode==1);
        var factory=LocalBattleSetup.CreateFactory(new BotCatalog(new Dictionary<BotRef,Func<IBattleBot>>{
            [b.Participants[0].Bot]=()=>a,[b.Participants[1].Bot]=()=>z}));
        var sends=new List<BattleTermination>();
        OperationStatus Send(BattleTermination t)
        {
            sends.Add(t);
            if(sends.Count==1) return OperationStatus.Conflict;
            if(sends.Count==2) return OperationStatus.NotFound;
            var status=f.Matchmaking.Terminate(t);
            return sends.Count==3?throw new TimeoutException():status;
        }
        host=new BattleHost(f.Initializer,factory,Send,f,s=>{
            seen++;
            Assert.Same(s,host.GetSnapshot(id));
            Assert.Equal("Busy",Assert.Throws<InvalidOperationException>(()=>host.Advance(id,s.Tick+1)).Message);
            throw observerError;
        });
        Assert.True(host.PrepareAndStart(id));
        var one=host.Advance(id,1);
        Assert.Same(observerError,host.GetObserverError(id));
        f.AssertBusy(b);
        if(mode==2) Assert.Equal("Busy",Assert.Throws<InvalidOperationException>(()=>host.Advance(id,2)).Message);
        else host.Advance(id,2);
        var done=host.GetCompletion(id)!;
        Assert.Equal(mode switch {0=>BattleEndReason.Victory,1=>BattleEndReason.Draw,_=>BattleEndReason.SimulationFailed},done.Termination.Reason);
        if(mode==2){Assert.Null(done.Result); Assert.Same(one,done.Snapshot);}
        else Assert.NotNull(done.Result);
        Assert.Equal(2,done.CleanupError!.InnerExceptions.Count);
        Assert.All(done.CleanupError.InnerExceptions,e=>Assert.Equal("cleanup",e.Message));
        Assert.Equal(OperationStatus.Conflict,host.GetDelivery(id)!.Status); f.AssertBusy(b);
        host.DeliverPending();
        Assert.Equal(OperationStatus.NotFound,host.GetDelivery(id)!.Status); f.AssertBusy(b);
        host.DeliverPending();
        Assert.IsType<TimeoutException>(host.GetDelivery(id)!.Error);
        Assert.All(b.Participants,p=>Assert.Null(f.Matchmaking.GetParticipation(p.PlayerId)));
        var next=new[]{f.NewRequest(1),f.NewRequest(2)};
        Assert.All(next,r=>Assert.Equal(OperationStatus.Applied,f.Matchmaking.SubmitApplication(r)));
        host.DeliverPending(); host.DeliverPending();
        Assert.Equal(OperationStatus.Duplicate,host.GetDelivery(id)!.Status);
        Assert.All(next,r=>Assert.Equal(new PlayerParticipation(r.ApplicationId,null),f.Matchmaking.GetParticipation(r.PlayerId)));
        Assert.Same(done,host.GetCompletion(id));
        Assert.Same(done.Snapshot,host.Advance(id,done.LastTick!.Value));
        Assert.Equal(4,sends.Count); Assert.All(sends,t=>Assert.Same(done.Termination,t));
        Assert.Same(observerError,host.GetObserverError(id));
        Assert.Equal(mode==2?1:2,seen); Assert.Equal(4,polls);
        Assert.Equal(1,a.Disposals); Assert.Equal(1,z.Disposals);
    }
}
```
</details>

<a id="fix-p3"></a>
## 26.12.2026 · Закрытие P3 · Ship

Первоначальный вывод и временные пробы выше сохранены. Причина замечания — разрыв в покрытии между тестом LocalBattle и проверками BattleHost после фиксации исхода. До фиксации шага повторный вход из бота проверялся только временно. На исходном BattleHost дефект исполнения не воспроизвёлся. Enter уже вызывается до возврата сохранённого снимка.

Добавлен постоянный [GetOrdersCannotReenterTheHostBeforeTheStepCommits](../tests/SpaceFleets.Integration.Tests/LifecycleFailureTests.cs#L232). Во время опроса второго бота на шаге 2 вызовы Advance для шагов 1 и 2, PrepareAndStart и DeliverPending получают Busy. Доступен только первый снимок. После выхода каждый бот опрошен ровно один раз за шаг, наблюдатель получил два снимка за два шага, завершения и доставки нет. Оба игрока остаются в бою. Шаг 3 заканчивается победой, каждый бот освобождён один раз. GetParticipation и повторная подача подтверждают освобождение обоих игроков.

Контроль чувствительности выполнен во временной копии. Перед Enter в BattleHost.Advance добавлен досрочный возврат сохранённого снимка при совпадении положительного номера. Тест упал на вложенном Advance(id, 1) с сообщением `Assert.Throws() Failure: No exception was thrown`. Это искусственная регрессия. В рабочем дереве производственный код не менялся.

Проверки на Windows, .NET SDK 10.0.402, Release

- `dotnet test tests/SpaceFleets.Integration.Tests -c Release --no-restore -m:1 --filter FullyQualifiedName~GetOrdersCannotReenterTheHostBeforeTheStepCommits` — 1/1 на исходной реализации, 0/1 в контрольной копии.
- `dotnet test tests/SpaceFleets.Integration.Tests -c Release --no-build --filter FullyQualifiedName~Lifecycle` — 15/15.
- `dotnet format SpaceFleets.slnx --verify-no-changes --no-restore` — код 0 после повтора вне песочницы. В песочнице канал MSBuild был недоступен с System.UnauthorizedAccessException.
- `git diff --check develop` — только уведомления Git о нормализации LF в CRLF для PROGRESS.md и PROMPTS.md.
- `python3 .codex/hooks/harness_gate.py verify` — код 0. Сборка без предупреждений и ошибок, 390/390 тестов .NET без пропусков. Покрытие отдельно не измерялось.
