# Независимое ревью F-04.7 · 26.12.2026

**Ship.** Подтверждённых замечаний нет. Готово к человеческому ревью. Независимый статический разбор harness_reviewer дал тот же вывод.

Проверено рабочее дерево feature/f04-outcome относительно develop (fc90f91). HEAD совпадает с базой. Помимо `git diff develop` учтены новые TickOutcome.cs, BattleResult.cs, OutcomeTests.cs и f04-outcome.md из `git ls-files -o --exclude-standard`. Основание — [план F-04.7](f04-battle-engine-plan.md#L97), [решения 23–24](../docs/ai/DECISIONS.md#L80) и [контракты](../docs/ai/CONTRACTS.md).

## Порядок и границы

[MotionStep.cs, строки 43–72](../src/SpaceFleets.BattleEngine/MotionStep.cs#L43) применяет потери всех групп контактов и завершает расчёт траекторий до единственного вызова [TickOutcome.Evaluate](../src/SpaceFleets.BattleEngine/TickOutcome.cs#L27). Выживание определяется по активным кораблям обеих флотилий. Уже выпущенная ракета может уничтожить последнюю цель после гибели стрелка.

| Остались активные корабли | 1199 | 1200 |
| --- | --- | --- |
| У обоих | BattleContinues, результата нет | Draw / TickLimit |
| Только у первого | Victory / Elimination первого | Victory / Elimination первого |
| Только у второго | Victory / Elimination второго | Victory / Elimination второго |
| Ни у кого | Draw / MutualDestruction | Draw / MutualDestruction |

Тик 1201 отклоняется без движения оставшихся ракет. В терминальном снимке одно событие BattleEnded в конце и нет BattleContinues.

[BattleState.cs, строки 43–87](../src/SpaceFleets.BattleEngine/BattleState.cs#L43) возвращает сохранённый снимок при повторе последнего шага. К моменту вызова получателя вход закрыт и результат зафиксирован. Ошибка получателя не откатывает бой и повтор шага не повторяет доставку. Ошибка часов до фиксации не публикует результат. [BattleSnapshot](../src/SpaceFleets.Contracts/BattleSnapshot.cs) хранит неизменяемые массивы значений и записей, рабочие изменения происходят на копиях.

## Свидетельства

`git diff --check develop` прошёл, Git предупредил о нормализации LF в CRLF в PROGRESS.md и PROMPTS.md. `python3 .codex/hooks/harness_gate.py verify` завершился с кодом 0. Сборка Release без предупреждений и ошибок. Прошли все 364 постоянных теста без пропусков (Contracts 6, BattleEngine 122, LocalHost 8, Integration 45, BattleInit 126, Matchmaking 57).

[OutcomeTests](../tests/SpaceFleets.BattleEngine.Tests/OutcomeTests.cs#L30) покрывают в том числе контакты на долях 23/30 и 23/25 одного тика, повторный вход и ошибки часов и получателя. [CollisionTests](../tests/SpaceFleets.Integration.Tests/CollisionTests.cs#L69) проверяют попадания на шагах 28, 1199 и 1200 и незавершённый полёт при лимите.

Дополнительно прошли 8 из 8 временных интеграционных проб. На поле шириной 372 с одним кораблём на сторону проверены оба направления одиночного огня, встречный огонь и поздний выстрел. При встречном огне первый корабль начинает движение, контакты происходят на долях 5/6 и 1. В обоих случаях итог — MutualDestruction. Поздний выстрел на 1199 оставляет бой активным до попадания на 1200, выстрел на 1200 оставляет ракету в полёте при TickLimit. В каждой пробе пять повторов вернули тот же объект, часы прочитаны один раз, получен один результат. После отклонения 1201 и устаревшего шага предыдущий снимок совпал с отдельно скопированными кораблями, ракетами, отрезками и событиями.

Проверен один последовательный владелец боя в памяти. Доставка после перезапуска процесса и подключение сессии выходят за границы F-04.7. Покрытие отдельно не измерялось.

<details>
<summary>Воспроизведение дополнительных проб</summary>

Временный файл tests/SpaceFleets.Integration.Tests/OutcomeReviewProbe.cs удалён после запуска. Команда — `dotnet test tests/SpaceFleets.Integration.Tests -c Release --no-restore -m:1 --filter "FullyQualifiedName~OutcomeReviewProbe"`.

```csharp
using System;
using System.Collections.Generic;
using System.Linq;
using SpaceFleets.BattleInit;
using SpaceFleets.BattleEngine;
using SpaceFleets.Contracts;
using SpaceFleets.LocalHost;
using Xunit;
namespace SpaceFleets.Integration.Tests;
public class OutcomeReviewProbe : TimeProvider
{
    private int reads;
    public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddSeconds(++reads);
    [Theory]
    [InlineData(1199, 0)]
    [InlineData(1199, 1)]
    [InlineData(1199, 2)]
    [InlineData(1199, 3)]
    [InlineData(1200, 0)]
    [InlineData(1200, 1)]
    [InlineData(1200, 2)]
    [InlineData(1200, 3)]
    public void Boundary(int tick, int mask)
    {
        var battle = new BattleFlow().CreateBattle(limited:false);
        var world = BattleWorld.Create(battle, new BattleSetupOptions(Width:372, ShipsPerFleet:1));
        var results = new List<BattleResult>();
        var state = new BattleState(BattleReadyMapper.FromWorld(world), timeProvider:this, onCompleted:results.Add);
        void Send(int side, int t, ShipAction action)
        {
            var s = world.Ships[side];
            var sink = state.Orders.Bind(s.PlayerId);
            var order = new ShipOrder(battle.BattleId,s.PlayerId,s.Id.FleetId,s.Id,Guid.NewGuid(),t,action);
            Assert.Equal(OrderStatus.Accepted,sink.Submit(order).Status);
        }
        for(int t=1;t<tick-1;t++) state.Advance(t);
        state.Orders.OpenTick(tick-1);
        if((mask&2)!=0) Send(1,tick-1,new Fire());
        if((mask&1)!=0) Send(0,tick-1,new Fire());
        var previous=state.Advance(tick-1);
        var saved=previous with {
            Ships=[..previous.Ships.Select(s=>s with {})],
            Rockets=[..previous.Rockets.Select(r=>r with {})],
            RocketPaths=[..previous.RocketPaths.Select(p=>p with {Start=p.Start with {},End=p.End with {}})],
            Events=[..previous.Events.Select(e=>e with {})]
        };
        Assert.Null(previous.Result);
        Assert.Equal(0,reads);
        state.Orders.OpenTick(tick);
        if(mask==3) Send(0,tick,new StartMove());
        if(mask==0) Send(0,tick,new Fire());
        Assert.Same(previous,state.Advance(tick-1));
        var last=state.Advance(tick);
        if(mask==0 && tick==1199)
        {
            Assert.Null(last.Result);
            Assert.Empty(results);
            Assert.Single(last.Rockets);
            last=state.Advance(1200);
            mask=1;
        }
        var result=Assert.IsType<BattleResult>(last.Result);
        Assert.Equal(last.Tick,result.FinalTick);
        var reason=mask switch {0=>BattleResultReason.TickLimit,3=>BattleResultReason.MutualDestruction,_=>BattleResultReason.Elimination};
        Assert.Equal(reason,result.Reason);
        FleetId? winner=mask switch {1=>world.Ships[0].Id.FleetId,2=>world.Ships[1].Id.FleetId,_=>null};
        Assert.Equal(winner,result.WinnerFleetId);
        if(mask==3)
        {
            var times=last.Events.Where(e=>e.Kind==BattleEventKind.ObjectsDestroyed && e.ShipId.HasValue)
                .Select(e=>e.ContactFraction!.Value).ToArray();
            Assert.Equal(2,times.Length);
            Assert.Equal(25d/30,times[0],12);
            Assert.Equal(1d,times[1],12);
        }
        Assert.Equal(BattleEventKind.BattleEnded,last.Events[^1].Kind);
        Assert.Single(last.Events,e=>e.Kind==BattleEventKind.BattleEnded);
        Assert.DoesNotContain(last.Events,e=>e.Kind==BattleEventKind.BattleContinues);
        for(int i=0;i<5;i++) Assert.Same(last,state.Advance(last.Tick));
        Assert.Throws<InvalidOperationException>(()=>state.Advance(1201));
        Assert.Throws<InvalidOperationException>(()=>state.Advance(last.Tick-1));
        Assert.Same(result,Assert.Single(results));
        Assert.Same(result,state.Result);
        Assert.Same(last,state.CurrentSnapshot);
        Assert.Equal(1,reads);
        Assert.Equal(saved,previous);
    }
}
```
</details>
