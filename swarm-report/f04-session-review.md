# F-04.8 · Независимое ревью передачи сессии · 26.12.2026

**Ship.** Подтверждённых замечаний нет. Готово к человеческому ревью. Независимый статический разбор harness_reviewer пришёл к тому же выводу.

База — develop и HEAD ветки feature/f04-session на 0c20bb0. Учтены `git diff develop` и `git ls-files -o --exclude-standard`. До ревью добавлено 6 файлов, изменено 6, удалено 0. Этот отчёт добавляет ещё один файл. Критерии взяты из [плана](f04-battle-engine-plan.md#L133), [контракта](../docs/ai/CONTRACTS.md#f04-session) и [событий F-03](../docs/ai/EVENTS.md).

## Владение и ошибки

- [LocalBattle.cs, строки 12–51](../src/SpaceFleets.LocalHost/LocalBattle.cs#L12). Закрытая сессия используется для проверки профиля и типов ботов, преобразования готового мира и получения фабрик. При false локальный адаптер не удерживает сессию. При исключении до принятия [BattleInitializer](../src/SpaceFleets.BattleInit/BattleInitializer.cs#L117) выполняет Rollback. В обоих случаях фаза PreparationFailed, очисткой распоряжается BattleInit. Проверены неподдерживаемый бот, отказ по профилю и отсутствие ключа Commands.
- После true и HandOff хост получает LocalBattle только при открытом допуске. Повтор подготовки того же боя отклонён, исходная сессия продолжает работу. При Dispose ссылка на ресурсы сбрасывается до внешней очистки. Даже при исключении одного бота оба освобождены по одному разу, повторный Dispose безопасен, фаза остаётся HandedOff.
- [LocalBattle.Advance](../src/SpaceFleets.LocalHost/LocalBattle.cs#L54) проверяет допуск и номер шага до опроса. При исключении на втором шаге от любой стороны вход движка закрывается. Пакет первой стороны отдельно не исполняется, снимок и квитанции первого шага сохраняются, повтор не вызывает ботов. Сессию до Dispose держит владелец.

## Опрос и изоляция

- Обязательная привязка Bind происходит при закрытом допуске F-03. Игровых вызовов GetOrders до OrdersOpen нет. Оба бота получают одну и ту же ссылку на снимок N−1. Первый пакет регистрируется до опроса второй стороны, применение команд и публикация квитанций происходят только после обоих пакетов.
- Хост выбирает отправителя из BotBinding.Context. [OrderInbox](../src/SpaceFleets.BattleEngine/OrderInbox.cs#L126) сверяет PlayerId, FleetId, ShipId.FleetId и владельца корабля. Штатный тест проверяет подделку отправителя и повторное использование ID законным владельцем. Дополнительно обе стороны подменяли только ShipId. Получены ForeignFleet, скорость кораблей осталась нулевой, оба законных выстрела исполнены.
- [LocalBattleSetup](../src/SpaceFleets.LocalHost/LocalBattleSetup.cs#L20) допускает полное совпадение basic v2. Фабрики собираются внутри каждого Scope после локальных подмен. В штатных тестах изолирован StartMove. В дополнительной проверке при общей фабрике запрет Fire дал ноль ракет в первом бою. Во втором было две ракеты на первом шаге и четыре на следующем после Dispose первого боя. Новая зависимость на BattleEngine ограничена LocalHost.

## Проверки

`dotnet test tests/SpaceFleets.Integration.Tests -c Release --no-restore -m:1 --filter "FullyQualifiedName~SessionReviewProbe|FullyQualifiedName~LocalBattle"` — 14/14, включая 11 постоянных случаев из [LocalBattleTests](../tests/SpaceFleets.Integration.Tests/LocalBattleTests.cs) и [LocalBattleSetupTests](../tests/SpaceFleets.Integration.Tests/LocalBattleSetupTests.cs) и три временных.

`git diff --check develop` прошёл с уведомлениями Git о замене LF на CRLF в PROGRESS.md и PROMPTS.md. `python3 .codex/hooks/harness_gate.py verify` завершился с кодом 0. Release собран без ошибок и предупреждений, 375/375 постоянных тестов прошли без пропусков.

Проверен один последовательный владелец, доверенные локальные сценарии и одна фабрика для двух боёв. Конкурентный доступ и произвольный код ботов вне контракта. Автоматическое завершение и доставка исхода относятся к F-04.9. Покрытие отдельно не измерялось.

<details>
<summary>Временный файл tests/SpaceFleets.Integration.Tests/SessionReviewProbe.cs для воспроизведения, удалён после запуска</summary>

```csharp
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using SpaceFleets.BattleInit;
using SpaceFleets.BattleEngine;
using SpaceFleets.Contracts;
using SpaceFleets.LocalHost;
using Xunit;
namespace SpaceFleets.Integration.Tests;
public class SessionReviewProbe
{
    private sealed class Deny : ICommand { public bool Execute()=>false; }
    private sealed class Bot(bool fail=false,bool cleanup=false) : IScenarioBot
    {
        public BotContext C=null!;
        public int Disposals;
        public List<BattleSnapshot> Seen=new();
        public void Bind(BotContext c) { C=c; Assert.Equal(OrderRejection.Closed,C.ProbeOrder(C.FleetId)); }
        public ImmutableArray<ShipOrder> GetOrders(BattleSnapshot s)
        {
            Assert.Null(C.ProbeOrder(C.FleetId));
            Seen.Add(s);
            if(fail && s.Tick==1) throw new ApplicationException();
            var own=new ShipOrder(C.BattleId,C.PlayerId,C.FleetId,new ShipId(C.FleetId,1),Guid.NewGuid(),s.Tick+1,new Fire());
            var enemy=s.Ships[0].Id.FleetId==C.FleetId?s.Ships[^1].Id:s.Ships[0].Id;
            return [own with {ShipId=enemy,OrderId=Guid.NewGuid(),Action=new StartMove()},own];
        }
        public void Dispose()
        {
            Disposals++;
            Assert.Equal(OrderRejection.Closed,C.ProbeOrder(C.FleetId));
            if(cleanup) throw new ApplicationException();
        }
    }
    private static BattleCreated Connect(BattleFlow f,int i)
    {
        var b=f.CreateBattle(i,limited:false);
        f.Deliver(b); f.ConnectBoth(b); return b;
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FailureAfterCommit(bool left)
    {
        var f=new BattleFlow(); var b=Connect(f,1);
        var a=new Bot(left); var z=new Bot(!left,true);
        var factory=LocalBattleSetup.CreateFactory(new BotCatalog(new Dictionary<BotRef,Func<IBattleBot>>{
            [b.Participants[0].Bot]=()=>a,[b.Participants[1].Bot]=()=>z}));
        var g=LocalBattle.PrepareAndStart(f.Initializer,b.BattleId,factory)!;
        Assert.Empty(a.Seen); Assert.Empty(z.Seen);
        Assert.Throws<InvalidOperationException>(()=>LocalBattle.PrepareAndStart(f.Initializer,b.BattleId,factory));
        var s=g.CurrentSnapshot;
        var first=g.Advance(1); var receipts=g.LastReceipts;
        Assert.Same(s,Assert.Single(a.Seen)); Assert.Same(s,Assert.Single(z.Seen));
        Assert.All(receipts,r=>Assert.Equal(OrderRejectionReason.ForeignFleet,r.Receipts[0].Reason));
        Assert.All(first.Ships,ship=>Assert.Equal(0,ship.Speed));
        Assert.Equal(2,first.Rockets.Length);
        Assert.Throws<ApplicationException>(()=>g.Advance(2));
        Assert.Throws<InvalidOperationException>(()=>g.Advance(2));
        Assert.Same(first,g.CurrentSnapshot); Assert.Equal(receipts,g.LastReceipts);
        Assert.Equal(2,a.Seen.Count); Assert.Equal(left?1:2,z.Seen.Count);
        Assert.Throws<AggregateException>(()=>g.Dispose()); g.Dispose();
        Assert.Equal(1,a.Disposals); Assert.Equal(1,z.Disposals);
        Assert.Equal(BattlePhase.HandedOff,f.Initializer.GetPhase(b.BattleId));
    }
    [Fact]
    public void FireOverride()
    {
        var f=new BattleFlow(); var b=Connect(f,1); var n=Connect(f,3);
        var factory=LocalBattleSetup.CreateFactory(new BotCatalog(new Dictionary<BotRef,Func<IBattleBot>>{
            [b.Participants[0].Bot]=()=>new Bot(),[b.Participants[1].Bot]=()=>new Bot()}),
            (scope,battle)=>{if(battle.BattleId==b.BattleId) scope.Override(LocalBattleSetup.Fire,()=> (_,_)=>new Deny());});
        using var g=LocalBattle.PrepareAndStart(f.Initializer,b.BattleId,factory)!;
        using var h=LocalBattle.PrepareAndStart(f.Initializer,n.BattleId,factory)!;
        Assert.Equal(2,h.Advance(1).Rockets.Length);
        Assert.Empty(g.Advance(1).Rockets);
        g.Dispose();
        Assert.Equal(4,h.Advance(2).Rockets.Length);
    }
}
```
</details>
