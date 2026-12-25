# Независимое ревью F-04.5 · Rework

26.12.2026 · feature/f04-fire. Проверены рабочее дерево и файлы из git ls-files --others --exclude-standard. Относительно локальной develop (9a5f3bb) до ревью 7 добавленных, 24 изменённых, 0 удалённых. HEAD совпадает с origin/develop (8ba8a9d). Между базами только документация PR №27. Относительно origin/develop 7 добавленных, 12 изменённых, 0 удалённых. Этот отчёт добавляет ещё один файл. Сверены [план PR 5](f04-battle-engine-plan.md#L130), [решения 17–22](../docs/ai/DECISIONS.md#L78) и [контракт](../docs/ai/CONTRACTS.md#f04-fire).

## P2 · Ракета выбывает на тик раньше при касании после длительного полёта

[LinearPath.cs:17](../src/SpaceFleets.BattleEngine/LinearPath.cs#L17) учитывает погрешность проекции одного шага. В [строках 31–36](../src/SpaceFleets.BattleEngine/LinearPath.cs#L31) к уже округлённой координате прибавляется очередное смещение. По [RocketFlight.cs:13](../src/SpaceFleets.BattleEngine/RocketFlight.cs#L13) доля меньше 1 означает выход. Ошибка накопления меняет состав снимка.

Ракета выпущена из (150, 150) под 45°. За 16 тиков проходит 400 единиц. Правая граница задана как 150 + 400 / √2. Ожидается касание на 16-м тике с EndFraction = 1, Exited = false, одной активной ракетой и выходом на 17-м тике с долей 0. Фактически X = 432,84271247461896, EndFraction = 0,9999999999999856, Exited = true, активных ракет 0. Отрезок 16-го тика сохранён, но на следующем тике пути от границы уже нет.

В контрольном запуске ширина увеличена до 432,8427124746191. Центр математически ещё внутри поля. Получены EndFraction = 0,999999999999992, Exited = true и 0 активных ракет. Это отдельный случай от уже исправленного в F-04.5 одиночного шага при 43°.

Требуется исключить накопление ошибки при классификации выхода, например вычислять конечную точку по исходной позиции и суммарному времени полёта. Сохранить непрерывность соседних путей и обрезку по первому пересечению. Закрепить тест на несколько тиков с точным касанием, недолётом и реальным выходом. Для недолёта достаточно требовать активную ракету и долю 1, координату сравнивать с расчётной с учётом точности.

## Остальные критерии

- [FireTests](../tests/SpaceFleets.BattleEngine.Tests/FireTests.cs#L23) подаёт Fire раньше Turn. После поворота на −90° ракета летит из (80, 240) в (80, 215) в этом же тике, корабль заканчивает шаг на Y = 239,25. Скорость 250, радиус 2. Очерёдность событий подтверждена [интеграционным тестом](../tests/SpaceFleets.Integration.Tests/MotionTests.cs#L56).
- Одинаковый приказ до закрытия пакета и на следующем тике возвращает квитанцию без новой ракеты. Повтор Advance возвращает тот же снимок. Ключ включает бой, игрока и ID приказа. Один ID разных игроков даёт две отдельные ракеты.
- Дальнейший поворот, остановка или неактивность стрелка не участвуют в расчёте полёта. Отказ фабрики и последующего правила не публикует ракету. Исключение отменяет шаг.
- [MotionStep.cs:35–52](../src/SpaceFleets.BattleEngine/MotionStep.cs#L35) сохраняет пути до отбора активных ракет. Выход сразу после запуска из X = 20 при 180° оставил путь до X = 0 с долей 0,8. Повтор шага сохранил путь. На следующем тике он исчез. Обработка столкновений относится к F-04.6 и не проверялась.

## Проверки и воспроизведение

Windows, SDK 10.0.402 x86, Release, DOTNET_PROCESSOR_COUNT=4. Оба прогона `dotnet test tests/SpaceFleets.Integration.Tests -c Release --no-restore -m:1 --filter "FullyQualifiedName~FireReviewProbe"` дали 3/4. Проверки ±120° и выхода в тик запуска прошли. Случай 45° упал на строке 50 по признаку преждевременного выхода. Для второго запуска заменено только значение Width. Временный tests/SpaceFleets.Integration.Tests/FireReviewProbe.cs удалён перед штатной проверкой.

`git diff --check develop`, `git diff --check origin/develop` и `python3 .codex/hooks/harness_gate.py verify` прошли. Штатные тесты 310/310, включая 82 BattleEngine и 31 интеграционный. Git предупредил о нормализации LF в CRLF для трёх документов. Покрытие заново не измерялось.

```csharp
using System;
using SpaceFleets.BattleInit;
using SpaceFleets.BattleEngine;
using SpaceFleets.Contracts;
using SpaceFleets.LocalHost;
using Xunit;
namespace SpaceFleets.Integration.Tests;
public class FireReviewProbe
{
    [Theory]
    [InlineData(-120, 2, 12)]
    [InlineData(120, 0, 12)]
    [InlineData(45, 0, 16)]
    [InlineData(180, 0, 1)]
    public void Contact(int angle, int index, int ticks)
    {
        var battle = new BattleFlow().CreateBattle(limited: false);
        var options = angle switch
        {
            45 => new BattleSetupOptions(Width: 150 + 400 / Math.Sqrt(2)),
            180 => new BattleSetupOptions(SideInset: 20),
            _ => new BattleSetupOptions()
        };
        var world = BattleWorld.Create(battle, options);
        var state = new BattleState(BattleReadyMapper.FromWorld(world));
        var s = world.Ships[index];
        var sink = state.Orders.Bind(s.PlayerId);
        ShipOrder Order(ShipAction action) => new(battle.BattleId, s.PlayerId, s.Id.FleetId, s.Id, Guid.NewGuid(), 1, action);
        state.Orders.OpenTick(1);
        var shot = Order(new Fire());
        Assert.Same(sink.Submit(shot), sink.Submit(shot));
        sink.Submit(Order(new Turn(angle)));
        var first = state.Advance(1);
        var launch = Assert.Single(first.RocketPaths);
        Assert.Equal((s.X, s.Y), (launch.Start.X, launch.Start.Y));
        Assert.Equal((angle + 360) % 360, launch.Start.HeadingDegrees);
        if (angle == 180)
        {
            Assert.True(launch.Exited);
            Assert.Equal(0.8, launch.EndFraction);
            Assert.Equal(0, launch.End.X);
            Assert.Empty(first.Rockets);
            Assert.Same(first, state.Advance(1));
            Assert.Empty(state.Advance(2).RocketPaths);
            return;
        }
        for (var t = 2; t <= ticks; t++) state.Advance(t);
        var p = Assert.Single(state.CurrentSnapshot.RocketPaths);
        var edge = angle == 45 ? options.Width : 0;
        Assert.True(!p.Exited && p.EndFraction == 1 && p.End.X == edge,
            $"X={p.End.X:R}, edge={edge:R}, fraction={p.EndFraction:R}, exited={p.Exited}, live={state.CurrentSnapshot.Rockets.Length}");
        Assert.Single(state.CurrentSnapshot.Rockets);
        var exit = Assert.Single(state.Advance(ticks + 1).RocketPaths);
        Assert.True(exit.Exited);
        Assert.Equal(0, exit.EndFraction);
    }
}
```

<a id="fire-fix"></a>
## 26.12.2026 · Исправление P2

Первоначальный вердикт Rework, оба наблюдения и диагностический код сохранены выше. Обе ширины поля выявили одну ошибку. До изменения движка добавлен [постоянный интеграционный тест](../tests/SpaceFleets.Integration.Tests/MotionTests.cs#L16) с четырьмя вариантами границы. Во всех случаях ракета стартует из мира F-03 после поворота на 45°.

| Смещение правой границы от 150 + 400 / √2 | До исправления | После исправления |
|---|---|---|
| 0 | На 16-м тике Exited = true | На 16-м тике ракета на границе, на 17-м выходит с долей 0 |
| +10⁻¹³ | На 16-м тике Exited = true | На 16-м тике ракета активна, выход на 17-м |
| +10⁻⁸ | Успех | Недолёт на 16-м тике, выход в начале 17-го |
| −10⁻⁸ | Успех | Выход до конца 16-го тика |

### Причина и исправление

Сложение приращений с округлённой координатой на каждом тике накапливало погрешность. Допуск зависел только от длины одного шага. В результате расчёт мог дать долю меньше единицы даже при касании в самом конце тика.

[RocketFlight](../src/SpaceFleets.BattleEngine/RocketFlight.cs) хранит стартовый снимок, текущее положение и число завершённых тиков полёта. Проекция считается от места запуска за весь путь. [LinearPath.Clip](../src/SpaceFleets.BattleEngine/LinearPath.cs) учитывает длину этой проекции при оценке погрешности. Обрезается только отрезок от предыдущего End до новой расчётной точки. Доля выхода остаётся локальной для тика. Для движения корабля масштаб допуска по-прежнему определяется одним шагом.

[MotionStep](../src/SpaceFleets.BattleEngine/MotionStep.cs) сохраняет путь выбывшей ракеты и готовит следующий набор активных полётов. [BattleState](../src/SpaceFleets.BattleEngine/BattleState.cs) заменяет его вместе со снимком после успешного расчёта. Повтор шага не меняет возраст. Публичный формат снимков сохранён. Столкновения не реализовывались.

### Повторные проверки

Windows, SDK 10.0.402 x86. Первую команду тестов выполнили до и после изменения движка. Сначала прошли 2/4, оба исходных случая упали с Assert.False() Failure на строке 51. После исправления прошли 4/4. Затем обе версии временной пробы из ревью запущены вместе с фильтром FireReviewProbe, прошли 8/8. Временный файл удалён до полной сборки.

```powershell
$env:DOTNET_PROCESSOR_COUNT='4'
$env:Configuration='Release'
dotnet test tests/SpaceFleets.Integration.Tests -c Release --no-restore -m:1 --filter "FullyQualifiedName~DiagonalFlightPreservesContactAndLocalExitTime"
dotnet test tests/SpaceFleets.Integration.Tests -c Release --no-restore -m:1 --filter "FullyQualifiedName~FireReviewProbe"
$env:ContinuousIntegrationBuild='true'
dotnet build SpaceFleets.slnx -c Release --no-restore --no-incremental -p:ContinuousIntegrationBuild=true
dotnet format SpaceFleets.slnx --verify-no-changes --no-restore
python3 .github/scripts/check_coverage_modules.py --results "$env:TEMP/space-fleets-fire-fix-$([guid]::NewGuid())"
git diff --check develop
git diff --check origin/develop
python3 .codex/hooks/harness_gate.py verify
```

Форматирование успешно. Release-сборка без ошибок и предупреждений. В каталоге `space-fleets-fire-fix-e673d164-9c0c-4540-8422-5760f45697bd` подтверждены 100% измеряемых строк и ветвлений пяти модулей. Для BattleEngine это 329/329 строк и 228/228 ветвлений. Обе проверки diff прошли с предупреждениями Git о нормализации LF в CRLF в четырёх документах. Итоговый harness_gate завершился с кодом 0. Повторно успешны 314/314 штатных тестов, включая 35 интеграционных.

**Повторное ревью — Ship.** P2 закрыт. Независимая статическая проверка исправления и регрессионных тестов прошла без замечаний.
