# Независимое ревью F-04.3 · Ship

25.12.2026. HEAD ветки feature/f04-orders и develop совпадают на 55009b5. Сравнение по git diff develop и git ls-files --others --exclude-standard включает 7 добавленных и 7 изменённых файлов, удалений нет. С отчётом добавлено 8 файлов. Сверены [план PR 3](f04-battle-engine-plan.md#L128), [решения 11–12](../docs/ai/DECISIONS.md#L71), [контракт](../docs/ai/CONTRACTS.md#f04-orders) и [события](../docs/ai/EVENTS.md). Блокирующих замечаний нет.

## P3 · Постоянный тест отказа не сравнивает рабочие корабли

[OrderInboxTests.cs, строки 152–164](../tests/SpaceFleets.BattleEngine.Tests/OrderInboxTests.cs#L152). Если при InvalidTurn код начнёт менять курс или топливо, тест по-прежнему сможет получить ожидаемые статусы и один принятый приказ. Сравнение на строке 201 относится к другому сценарию. Рекомендуется сохранить копию state.Ships до отправки и сопоставить её с состоянием после отказа, повтора и конфликта. Проверить одну регистрацию исходного отказа в Receipts. В текущей реализации мутация не обнаружена. Дополнительная проверка приведена ниже.

## Результаты проверки

`git diff --check develop` и `python3 .codex/hooks/harness_gate.py verify` завершились с кодом 0. Release-сборка без предупреждений и ошибок. После удаления временной пробы прошли 250/250 штатных тестов, включая 23 BattleEngine и 30 интеграционных. Git предупредил о нормализации LF в CRLF для четырёх документов.

- [Submit](../src/SpaceFleets.BattleEngine/OrderInbox.cs#L119) сначала проверяет открытие входа, бой, игрока и непустой OrderId. Чужой отправитель получает WrongPlayer до обращения к журналу владельца. Отдельные журналы сторон и боёв изолируют одинаковые ID.
- Существующая квитанция имеет приоритет перед квотой, сроком и активностью. Равный запрос получает тот же объект даже после смены тика и выбытия корабля. Изменение TargetTick, корабля, флота или действия при том же ключе даёт Conflict без замены оригинала. Отказ FutureTick сохраняется и при наступлении запрошенного тика. Для исправления нужен новый ID.
- [TryReserve](../src/SpaceFleets.BattleEngine/OrderInbox.cs#L139) для нового ключа различает StaleTick и FutureTick, проверяет обе ссылки на флот, диапазон номера, текущего владельца, идентичность, активность и параметры действия. Слот резервируется после проверок. Если нарушены одновременно срок и принадлежность, возвращается причина по тику. План требует обе проверки и приоритет поиска квитанции, отдельный приоритет между этими двумя ошибками в контракте зафиксирован в пользу тика.
- [Пакет](../src/SpaceFleets.BattleEngine/OrderInbox.cs#L90) проверяется на размер и остаток квоты до регистрации. Содержательный отказ занимает одну запись и единицу квоты стороны. Повтор и конфликт не создают регистрации или команды. В закрытый пакет исполнения попадают только принятые действия. Событие «Приказ отклонен» будет строиться по первой квитанции в последующих этапах.
- [Интеграционный тест](../tests/SpaceFleets.Integration.Tests/OrderIntakeTests.cs#L13) использует реальные привязки F-03. Выдача порта и открытие пакета выполняются тестовым владельцем. Проверка ограничена последовательным приёмом. Опрос ботов, исполнение команд и публикация событий не входят в F-04.3. Покрытие заново не измерялось.

## Дополнительный сценарий

Windows, SDK 10.0.402 x86, DOTNET_PROCESSOR_COUNT=2. Временно добавлен tests/SpaceFleets.BattleEngine.Tests/ReviewOrdersProbe.cs. Команда `dotnet test tests/SpaceFleets.BattleEngine.Tests -c Release --no-restore -m:1` прошла 24/24 вместе с пробой. Файл удалён до полной проверки.

Один ID получил ForeignFleet у первой стороны и Accepted у второй. После исчерпания квоты первой стороны точный повтор вернул исходный отказ, изменения тика и корабля дали Conflict. При закрытии получены четыре регистрации и один приказ второй стороны. На следующем тике повторы обеих сторон вернули оригиналы, пакет остался пустым. Рабочие корабли и снимок тика 0 совпали с исходными.

```csharp
using System;
using System.Linq;
using SpaceFleets.Contracts;
using Xunit;
namespace SpaceFleets.BattleEngine.Tests;
public class ReviewOrdersProbe
{
    [Fact]
    public void RejectionIsolation()
    {
        var s = new BattleState(BattleStateTests.CreateReady());
        var before = s.Ships.ToArray();
        var a = before[0];
        var b = before[1];
        var left = s.Orders.Bind(a.PlayerId);
        var right = s.Orders.Bind(b.PlayerId);
        var bad = new ShipOrder(s.Ready.Battle.BattleId, a.PlayerId, a.Id.FleetId, b.Id, Guid.NewGuid(), 1, new Fire());
        var good = bad with { PlayerId = b.PlayerId, FleetId = b.Id.FleetId };
        s.Orders.OpenTick(1);
        var denied = left.Submit(bad);
        Assert.Equal(OrderRejectionReason.ForeignFleet, denied.Reason);
        var accepted = right.Submit(good);
        Assert.Equal(OrderStatus.Accepted, accepted.Status);
        Assert.Equal(OrderRejectionReason.WrongPlayer, left.Submit(good).Reason);
        Assert.Equal(OrderRejectionReason.StaleTick, left.Submit(bad with { OrderId = Guid.NewGuid(), ShipId = a.Id, TargetTick = 0 }).Reason);
        Assert.Equal(OrderRejectionReason.InvalidTurn, left.Submit(bad with { OrderId = Guid.NewGuid(), ShipId = a.Id, Action = new Turn(0) }).Reason);
        var repeats = left.SubmitBatch([bad, bad with { TargetTick = 2 }, bad with { ShipId = a.Id }]);
        Assert.Same(denied, repeats[0]);
        Assert.All(repeats.Skip(1), r => Assert.Equal(OrderStatus.Conflict, r.Status));
        var packet = s.Orders.CloseTick(1);
        Assert.Equal(good, Assert.Single(packet.Orders));
        Assert.Equal(4, packet.Receipts.Length);
        s.Orders.OpenTick(2);
        Assert.Same(denied, left.Submit(bad));
        Assert.Same(accepted, right.Submit(good));
        Assert.Equal(OrderStatus.Conflict, left.Submit(bad with { TargetTick = 2 }).Status);
        var next = s.Orders.CloseTick(2);
        Assert.Empty(next.Receipts);
        Assert.Empty(next.Orders);
        Assert.Equal(before, s.Ships);
        Assert.Equal(before.AsSpan(), s.InitialSnapshot.Ships.AsSpan());
        Assert.Equal(0, s.InitialSnapshot.Tick);
    }
}
```

<a id="p3-fix"></a>
## 25.12.2026 · P3 закрыто

Первоначальное замечание сохранено выше. В [постоянном тесте](../tests/SpaceFleets.BattleEngine.Tests/OrderInboxTests.cs#L152) до первой отправки копируется массив неизменяемых ShipSnapshot. Все корабли сравниваются с этой копией отдельно после InvalidTurn, точного повтора и Conflict при смене угла под тем же ID. В закрытом пакете проверяется единственная исходная квитанция отказа по OrderId. Допустимый поворот с новым ID по-прежнему занимает свободный слот.

Для проверки чувствительности временно изменили в самом тесте топливо после отказа при −181°, активность второго корабля после повтора при 0° и курс после конфликта при 181°. Все три варианта упали на соответствующих сравнениях с `Assert.Equal() Failure: Collections differ`. После удаления контрольных изменений та же команда прошла 3/3. Производственный код не менялся.

```powershell
dotnet test tests/SpaceFleets.BattleEngine.Tests -c Release --no-restore -m:1 --filter "FullyQualifiedName~InvalidTurnDoesNotReserveAnActionSlot"
git diff --check develop
python3 .codex/hooks/harness_gate.py verify
```

Windows, SDK 10.0.402 x86, Release, DOTNET_PROCESSOR_COUNT=2. Итоговая проверка завершилась с кодом 0. Сборка без предупреждений и ошибок, 250/250 тестов прошли. Git предупредил о нормализации LF в CRLF для четырёх документов. Покрытие повторно не измерялось. Вердикт Ship сохранён.
