# Независимое ревью F-04.4 · Rework

25.12.2026. HEAD feature/f04-motion и develop совпадают на aa57dde. По git diff develop и git ls-files --others --exclude-standard до ревью добавлено 8 файлов, изменено 9, удалено 0. С отчётом и GOTCHAS добавлено 9, изменено 10, удалено 0. Проверены [план PR 4](f04-battle-engine-plan.md#L129), [решения 14–16 и 27–29](../docs/ai/DECISIONS.md#L73) и [контракт шага](../docs/ai/CONTRACTS.md#f04-motion).

## P2 · Корабль сохраняет ход при касании стены в конце тика

[MoveCommand.cs, строки 50–56](../src/SpaceFleets.BattleEngine/MoveCommand.cs#L50). Для мира F-03 с SideInset = 3,5 и ShipRadius = 1 на первом шаге поданы StartMove и Turn(120). За 100 мс при скорости 50 смещение по X равно 5 × cos(120°) = −2,5. Центр должен остановиться при X = 1. На втором шаге подан только Turn(−120). Ожидалось сохранение X = 1 и нулевой скорости на обоих шагах.

Фактически получено `x1=1,0000000000000009, v1=50, x2=6,000000000000001, v2=50`. После округления компоненты направления строгое сравнение start + delta <= min пропускает касание. ContactTime возвращает бесконечность, [строка 42](../src/SpaceFleets.BattleEngine/MoveCommand.cs#L42) пропускает остановку. На следующем тике поворот без StartMove перемещает корабль на пять единиц. При −120° тот же сценарий проходит.

Требуется учитывать погрешность вычисления проекции на конечной точке шага для обеих осей и обеих границ. При подтверждённом контакте фиксировать границу и нулевую скорость, сохраняя общее время первого касания. Закрепить тест ниже, добавить близкий недолёт за пределами погрешности и проверить движение от стены и вдоль неё. Простое округление отображаемой координаты не исправит скорость.

## P3 · Условие запуска проверяется в двух местах

[MotionStep.cs, строки 51–56](../src/SpaceFleets.BattleEngine/MotionStep.cs#L51) и [MotionCommands.cs, строки 38–40](../src/SpaceFleets.BattleEngine/MotionCommands.cs#L38) проверяют ненулевую скорость. Сейчас результат соответствует правилам. При замене стратегии запуска фабрика не вызывается для движущегося корабля. Рекомендуется сосредоточить предусловие в команде и вернуть причину отказа для события AlreadyMoving. Шагу оставить порядок фаз, фиксацию результата и события.

## Остальные критерии

- Команды получают IRotatable, IDrive или IMovable. [ShipMotionAdapter](../src/SpaceFleets.BattleEngine/ShipMotionAdapter.cs#L6) изолирует изменения действия. CompositeCommand прерывается по первому отказу. Атомарность обеспечивает отбрасывание адаптера вызывающим кодом. В [двух Scope](../tests/SpaceFleets.Integration.Tests/MotionTests.cs#L15) подмена Move влияет только на один бой.
- Для [F-05](f04-battle-engine-plan.md#L90) базовый Move можно обернуть проверкой и списанием. Понадобится отдельная возможность чтения и записи Fuel на том же черновике и перенос топлива в Snapshot. Внешнее списание не откатится при исключении. Проверка поддержки профилей в сессии запланирована в F-04.8. До неё прямой вызов Advance не проверяет поддержку fuel.
- Проверены переходы 0° → 350° → 10° → 350°, поворот перед запуском независимо от порядка подачи, движение без новых приказов и ненулевая начальная скорость. [Тесты геометрии](../tests/SpaceFleets.BattleEngine.Tests/MoveCommandTests.cs) охватывают оси, диагонали, угол, движение вдоль границы и внутрь. При пересечении используется одно время по обеим осям.
- [Тесты шага](../tests/SpaceFleets.BattleEngine.Tests/MotionStepTests.cs) подтверждают повтор без потребления следующего пакета и повторных вызовов команд. Отказ поворота или запуска отбрасывает изменения действия. Отказ первого перемещения отменяет запуск и событие успеха, сохраняя независимый поворот. При исключении после движения первого корабля сохраняется предыдущий снимок, вход закрывается.
- Проверка относится к последовательному исполнению. Стрельба, столкновения и фактический расход топлива не входят в F-04.4. Покрытие заново не измерялось.

## Воспроизведение и проверки

Windows, SDK 10.0.402 x86, DOTNET_PROCESSOR_COUNT=2, Release. Временный файл tests/SpaceFleets.Integration.Tests/MotionReviewProbe.cs приведён ниже. Команда `dotnet test tests/SpaceFleets.Integration.Tests -c Release --no-restore -m:1 --filter "FullyQualifiedName~Motion"` дала 3 успешных случая из 4. Упал EndOfTickContact(120). После удаления временного файла прошли `git diff --check develop` и `python3 .codex/hooks/harness_gate.py verify`. Сборка без ошибок и предупреждений, 284/284 штатных теста, включая 56 BattleEngine и 31 интеграционный. Git предупредил о нормализации LF в CRLF.

```csharp
using System;
using SpaceFleets.BattleInit;
using SpaceFleets.BattleEngine;
using SpaceFleets.Contracts;
using SpaceFleets.LocalHost;
using Xunit;
namespace SpaceFleets.Integration.Tests;
public class MotionReviewProbe
{
    [Theory]
    [InlineData(120)]
    [InlineData(-120)]
    public void EndOfTickContact(int angle)
    {
        var battle = new BattleFlow().CreateBattle(limited: false);
        var world = BattleWorld.Create(battle, new BattleSetupOptions(SideInset: 3.5, ShipRadius: 1));
        var state = new BattleState(BattleReadyMapper.FromWorld(world));
        var ship = world.Ships[0];
        var sink = state.Orders.Bind(ship.PlayerId);
        void Send(int tick, ShipAction action) =>
            Assert.Equal(OrderStatus.Accepted, sink.Submit(new(battle.BattleId, ship.PlayerId,
                ship.Id.FleetId, ship.Id, Guid.NewGuid(), tick, action)).Status);
        state.Orders.OpenTick(1);
        Send(1, new StartMove());
        Send(1, new Turn(angle));
        var first = state.Advance(1);
        Assert.Same(first, state.Advance(1));
        state.Orders.OpenTick(2);
        Send(2, new Turn(-angle));
        var second = state.Advance(2);
        var a = first.Ships[0];
        var b = second.Ships[0];
        Assert.True(a.Speed == 0 && b.X == 1, $"x1={a.X:R}, v1={a.Speed}, x2={b.X:R}, v2={b.Speed}");
    }
    [Fact]
    public void Wrap()
    {
        var battle = new BattleFlow().CreateBattle(limited: false);
        var world = BattleWorld.Create(battle, new BattleSetupOptions());
        var state = new BattleState(BattleReadyMapper.FromWorld(world));
        var ship = world.Ships[0];
        var sink = state.Orders.Bind(ship.PlayerId);
        foreach (var (tick, delta, expected) in new[] { (1,-10,350), (2,20,10), (3,-20,350) })
        {
            state.Orders.OpenTick(tick);
            sink.Submit(new(battle.BattleId, ship.PlayerId, ship.Id.FleetId, ship.Id, Guid.NewGuid(), tick, new Turn(delta)));
            Assert.Equal(expected, state.Advance(tick).Ships[0].HeadingDegrees);
        }
    }
}
```

<a id="motion-fixes"></a>
## 25.12.2026 · Исправления по итогам ревью

Первоначальный вердикт Rework, данные неудачного прогона и код диагностики сохранены выше. Сначала добавлены восемь постоянных проверок. В Windows на SDK 10.0.402 x86 с DOTNET_PROCESSOR_COUNT=2 выполнили одну и ту же команду до правок производственного кода и после них.

```powershell
dotnet test tests/SpaceFleets.BattleEngine.Tests -c Release --no-restore -m:1 --filter "FullyQualifiedName~EndOfTickContact|FullyQualifiedName~MovingShipUsesConfiguredStartRule|FullyQualifiedName~NearMiss"
```

| Сценарий | До | После |
|---|---|---|
| Касание при +120° | Скорость 50 вместо 0 | X = 1, скорость 0, после поворота без запуска корабль стоит |
| Касание при −120° | Успех | Успех |
| Недолёт на 10⁻⁹ у четырёх стен | 4/4 | 4/4, скорость 50 |
| Настроенная проверка запуска пропускает или отклоняет приказ на ходу | В обоих случаях 0 вызовов вместо 1 | По одному вызову, причины AlreadyMoving и CommandRejected соответственно |

Первый прогон дал 5/8. После исправлений прошли 8/8. Отдельно повторена команда из раздела воспроизведения с исходным временным MotionReviewProbe.cs. Прошли 4/4 вместо 3/4. Временный файл удалён до полной сборки.

### P2 · Остановка при касании

[MoveCommand](../src/SpaceFleets.BattleEngine/MoveCommand.cs#L34) учитывает погрешность преобразования курса и проекции пути. Выбран допуск в восемь интервалов между соседними double у единицы, умноженных на длину шага. Масштаб зависит от пройденного пути. Проверка знака исключает неподвижную компоненту. Оба направления используют одно время первого контакта. Близкое к концу шага касание фиксирует координату границы и обнуляет скорость. [Тест шага](../tests/SpaceFleets.BattleEngine.Tests/MotionStepTests.cs#L77) проверяет также повтор и поворот на следующем тике. [Тесты недолёта](../tests/SpaceFleets.BattleEngine.Tests/MoveCommandTests.cs) защищают от преждевременной остановки.

### P3 · Ответственность за отказ запуска

[MotionStep](../src/SpaceFleets.BattleEngine/MotionStep.cs#L50) прежде проверял скорость до создания команды, поэтому подменённая стратегия не выполнялась. Теперь решение о возможности запуска принимает [StartMoveCommand](../src/SpaceFleets.BattleEngine/MotionCommands.cs#L36). Сохранён bool Execute(). После отказа шаг получает RejectionReason от команды. Для базового запуска это AlreadyMoving, по умолчанию для правил CommandRejected. CompositeCommand передаёт причину первой отказавшей команды. [Тест стратегии](../tests/SpaceFleets.BattleEngine.Tests/MotionStepTests.cs#L100) проверяет обе причины, отсутствие повторного вызова при дубликате шага и продолжение движения с прежней скоростью.

### Полная проверка

```powershell
$env:Configuration='Release'
$env:ContinuousIntegrationBuild='true'
dotnet build SpaceFleets.slnx -c Release --no-restore --no-incremental -p:ContinuousIntegrationBuild=true
dotnet format SpaceFleets.slnx --verify-no-changes --no-restore
python3 .github/scripts/check_coverage_modules.py --results "$env:TEMP/space-fleets-motion-fix-$([guid]::NewGuid())"
git diff --check develop
python3 .codex/hooks/harness_gate.py verify
```

Форматирование и Release-сборка прошли без ошибок и предупреждений. В каталоге `space-fleets-motion-fix-d30965f9-111e-4bd9-9c88-e60c8b43f8fc` подтверждены 292/292 теста и 100% измеряемых строк и ветвлений пяти модулей. Для BattleEngine это 271/271 строк и 212/212 ветвлений. Итоговый harness_gate завершился с кодом 0 и повторно выполнил 292 теста. Git предупредил о нормализации LF в CRLF в четырёх документах.

**Повторное ревью — Ship.** P2 и P3 закрыты, независимая статическая проверка исправлений прошла без замечаний. Изменения ограничены F-04.4.
