# Независимое ревью F-04.6 · Rework

26.12.2026 · feature/f04-collisions. HEAD, develop и origin/develop совпадают на 515c453. По git diff develop и git ls-files --others --exclude-standard до ревью 6 добавленных, 10 изменённых, 0 удалённых файлов. С этим отчётом добавлено 7. Проверены [план PR 6](f04-battle-engine-plan.md#L72), [решения 20–22](../docs/ai/DECISIONS.md#L79), [контракт](../docs/ai/CONTRACTS.md#f04-collisions) и переходы [EVENTS](../docs/ai/EVENTS.md). Подтверждены два P2, меняющие состав потерь.

## P2 · Ложное попадание из-за масштаба другой координаты

[ContactTime.cs:25–28, 43–45](../src/SpaceFleets.BattleEngine/ContactTime.cs#L25). На валидном поле F-03 шириной 100 и высотой 2 × 10¹⁵ два неподвижных корабля радиусом 1 находятся в (48,25 по X, 10¹⁵ по Y) и (51,75 по X, 10¹⁵ по Y). Левый корабль поворачивает на 90° и стреляет вертикально вверх. Радиус ракеты 2. Квадрат расстояния равен 3,5² + (25t)², минимум 12,25 больше 9. Зазор 0,5 точно представим. На таком же поле высотой 200 тест проходит.

При большой высоте получено `active=False, rockets=0, t=0`. Общий максимум координат даёт допуск около 5,329 в единицах квадрата расстояния. Он больше c = 3,25. Алгоритм объявляет контакт уже в начале участка. Абсолютная величина Y не должна перекрывать зазор по X.

Требуется учитывать вклад каждой компоненты в погрешность расстояния и дискриминанта. Проверить начальный контакт, касание в середине, конец участка и перенос по обеим осям. Сохранить существующий тест диагонального касания после переноса. Уменьшение одной общей константы не устраняет зависимость от поперечной координаты.

## P2 · Включительная граница окна одновременности теряет вторую цель

[CollisionResolver.cs:53–66](../src/SpaceFleets.BattleEngine/CollisionResolver.cs#L53). Ракета идёт от (100, 100) вправо на 25. Две цели движутся вправо на 25 − 10⁹ × 2⁻²⁶. Их координаты X равны 107,5 и 107,5 + 2⁻²⁶, координаты Y равны 103 и 97. Сумма радиусов 3. Оба контакта касательные. Начальные координаты и смещения точно представимы в double.

Время между касаниями в точности равно 2⁻²⁶ / (10⁹ × 2⁻²⁶) = 10⁻⁹. По контракту одна ракета должна уничтожить обе цели в одной группе. Получено `hits=1, t1=0,50331648, t2=0,503316481, limit=0,5033164809999999`. Сумма первого времени и окна округляется вниз. Вторая пара исключается после потери ракеты. Контрольные интервалы 0,999 и 1,001 от порога дали ожидаемые две и одну потери кораблей.

Требуется учесть округление вычисленных времён и порога при сравнении с включительной границей. Сохранить привязку к первому действующему контакту и запрет цепочного расширения. Простое вычитание двух времён также подвержено округлению. Закрепить все три варианта и перестановку целей.

## Проверка математики и последовательности

- На общем линейном участке положим p равным разности начальных координат, v — относительному смещению, R — сумме радиусов. Уравнение a·u² − 2b·u + c = 0 при a = v·v, b = −p·v, c = p·p − R² эквивалентно условию контакта. Выражения D = aR² − cross(p,v)² и u = c/(b + √D) корректны для сближения снаружи. Начальное пересечение проверяется до корня. При нулевой относительной скорости снаружи b = 0. Пролёт обнаруживается даже при обоих концах вне цели.
- [Разбиение пути](../src/SpaceFleets.BattleEngine/ContactTime.cs#L11) ограничивает общий участок минимумом момента остановки и выхода. После остановки до выхода ракеты проверяется неподвижная цель. По [MotionStep](../src/SpaceFleets.BattleEngine/MotionStep.cs#L43) контакт при выходе имеет приоритет. Координаты потерь вычисляются с учётом длительности соответствующего пути. Повтор шага читает сохранённый снимок.
- В [CollisionResolver](../src/SpaceFleets.BattleEngine/CollisionResolver.cs#L35) пары сортируются по времени и ключам. Неактивные и союзные цели исключены. Ранее уничтоженная ракета или цель не открывает окно. Все допустимые пары группы определяются до применения потерь. TryAdd исключает повтор события одного объекта. Следующая ракета может пройти сквозь место уже уничтоженной цели.
- Проверены все 36 сочетаний перестановок трёх целей и трёх ракет. Первая ракета уничтожает ближнюю цель при t = 0,16. Обе следующие пропускают её и одновременно касаются двух дальних при t = 0,88. Совпали словари потерь, времена и порядок всех шести событий. Это проверка порядка обхода кандидатов при сохранении идентификаторов.
- Независимая сверка на 20 000 траекторий с seed 460 использовала минимум расстояния на каждом участке и 60 итераций деления пополам до первого контакта. Для этих данных совпали наличие контакта и время с абсолютной погрешностью не более 10⁻¹⁰. Случайная выборка не покрывает все масштабы и точные пороги.
- [Интеграционные тесты](../tests/SpaceFleets.Integration.Tests/CollisionTests.cs) охватывают встречные выстрелы, попадания на шагах 28 и 1200, поздний запуск и запрет приказов выбывшему кораблю. Изменение MotionTests на один ряд обосновано отдельным тестом перехвата ракеты во втором ряду. Определение победителя и завершение боя относятся к F-04.7.

## Проверки и воспроизведение

Windows, Release, DOTNET_PROCESSOR_COUNT=4. Временные файлы ниже запускались по одному, после прогона удалены. Постоянные тесты и производственный код при ревью не менялись.

```powershell
dotnet test tests/SpaceFleets.Integration.Tests -c Release --no-restore -m:1 --filter "FullyQualifiedName~CollisionReviewProbe"
dotnet test tests/SpaceFleets.BattleEngine.Tests -c Release --no-restore -m:1 --filter "FullyQualifiedName~CollisionReviewProbe"
git diff --check develop
python3 .codex/hooks/harness_gate.py verify
```

Дополнительные прогоны дали 1/2 и 4/5. После удаления проб штатная проверка прошла 344/344, включая 106 BattleEngine и 41 интеграционный тест. Сборка без предупреждений и ошибок. Обе итоговые команды завершились с кодом 0. Git предупредил о нормализации LF в CRLF для трёх документов. Покрытие заново не измерялось.

### tests/SpaceFleets.Integration.Tests/CollisionReviewProbe.cs

```csharp
using System;
using System.Linq;
using SpaceFleets.BattleInit;
using SpaceFleets.BattleEngine;
using SpaceFleets.Contracts;
using SpaceFleets.LocalHost;
using Xunit;
namespace SpaceFleets.Integration.Tests;
public class CollisionReviewProbe
{
    [Theory]
    [InlineData(200)]
    [InlineData(2e15)]
    public void VerticalMiss(double height)
    {
        var battle = new BattleFlow().CreateBattle(limited: false);
        var options = new BattleSetupOptions(Width: 100, Height: height, ShipsPerFleet: 1,
            SideInset: 48.25, ShipRadius: 1);
        var world = BattleWorld.Create(battle, options);
        var state = new BattleState(BattleReadyMapper.FromWorld(world));
        var s = world.Ships[0];
        var sink = state.Orders.Bind(s.PlayerId);
        state.Orders.OpenTick(1);
        foreach (var action in new ShipAction[] { new Turn(90), new Fire() })
            Assert.Equal(OrderStatus.Accepted, sink.Submit(new(battle.BattleId, s.PlayerId,
                s.Id.FleetId, s.Id, Guid.NewGuid(), 1, action)).Status);
        var result = state.Advance(1);
        var path = Assert.Single(result.RocketPaths);
        Assert.True(result.Ships[1].IsActive && result.Rockets.Length == 1,
            $"active={result.Ships[1].IsActive}, rockets={result.Rockets.Length}, t={path.EndFraction:R}");
    }
}
```

### tests/SpaceFleets.BattleEngine.Tests/CollisionReviewProbe.cs

```csharp
using System;
using System.Linq;
using SpaceFleets.Contracts;
using Xunit;
namespace SpaceFleets.BattleEngine.Tests;
public class CollisionReviewProbe
{
    private readonly BattleReady ready = BattleStateTests.CreateReady();
    private ShipPath Ship(int i, double x, double y, double dx = 0)
    {
        var s = ready.Ships[1];
        var a = s with { Id = new ShipId(s.Id.FleetId, i), Radius = 1, X = x, Y = y, Speed = dx * 10, HeadingDegrees = 0 };
        return new ShipPath(a, a with { X = x + dx }, 1);
    }
    private RocketPath Rocket(double x, double y)
    {
        var s = ready.Ships[0];
        var a = new RocketSnapshot(new(ready.Battle.BattleId, s.PlayerId, Guid.NewGuid()), s.Id, x, y, 0, 250, 2);
        return new RocketPath(a, a with { X = x + 25 }, 1, false);
    }
    [Theory]
    [InlineData(0.999, 2)]
    [InlineData(1, 2)]
    [InlineData(1.001, 1)]
    public void InclusiveWindow(double factor, int expected)
    {
        var gap = Math.ScaleB(1d, -26);
        var dx = 25 - 1e9 * gap;
        var a = Ship(1, 107.5, 103, dx);
        var b = Ship(2, 107.5 + gap * factor, 97, dx);
        var rocket = Rocket(100, 100);
        var t1 = ContactTime.First(rocket, a)!.Value;
        var t2 = ContactTime.First(rocket, b)!.Value;
        var result = CollisionResolver.Resolve([a,b], [rocket]);
        Assert.True(result.Ships.Count == expected,
            $"hits={result.Ships.Count}, t1={t1:R}, t2={t2:R}, limit={t1 + 1e-9:R}");
    }
    [Fact]
    public void AllPermutations()
    {
        var ships = new[] { Ship(1,112,100), Ship(2,122,103), Ship(3,122,97) };
        var rockets = new[] { Rocket(100,100), Rocket(105,100), Rocket(100,100) };
        var expected = CollisionResolver.Resolve(ships,rockets);
        Assert.Equal(6,expected.Events.Count);
        Assert.Equal(0.16,expected.Ships[ships[0].Start.Id],12);
        Assert.Equal(0.88,expected.Ships[ships[1].Start.Id],12);
        Assert.Equal(0.88,expected.Ships[ships[2].Start.Id],12);
        int[][] permutations = [[0,1,2],[0,2,1],[1,0,2],[1,2,0],[2,0,1],[2,1,0]];
        foreach(var p in permutations)
        foreach(var q in permutations)
        {
            var r = CollisionResolver.Resolve(p.Select(i=>ships[i]).ToArray(),q.Select(i=>rockets[i]));
            Assert.Equal(expected.Events,r.Events);
            Assert.Equal(expected.Ships,r.Ships);
            Assert.Equal(expected.Rockets,r.Rockets);
        }
    }
    [Fact]
    public void ClosestApproachReference()
    {
        var random = new Random(460);
        for (int i=0; i<20000; i++)
        {
            double exit = (1+random.Next(100))/100d;
            double stop = (1+random.Next(100))/100d;
            double x = random.NextDouble()*50-10, y = random.NextDouble()*30-15;
            double vx = random.NextDouble()*60-30, vy = random.NextDouble()*60-30;
            var rocket = Rocket(100,100);
            rocket = rocket with { End = rocket.End with { X=100+25*exit }, EndFraction=exit, Exited=exit<1 };
            var ship = Ship(1,100+x,100+y);
            ship = ship with { End = ship.End with { X=100+x+vx*stop,Y=100+y+vy*stop }, EndFraction=stop };
            double Distance(double t)
            {
                double a=x+vx*Math.Min(stop,t)-25*t, b=y+vy*Math.Min(stop,t);
                return a*a+b*b;
            }
            double? expected=null;
            foreach(var (lo,hi) in new[] { (0d,Math.Min(stop,exit)),(Math.Min(stop,exit),exit) })
            {
                if (Distance(lo)<=9) { expected=lo; break; }
                if (lo==hi) continue;
                double ax=lo==0?vx-25:-25, ay=lo==0?vy:0;
                double l=lo, r=Math.Clamp(lo-((x+vx*lo-25*lo)*ax+(y+vy*lo)*ay)/(ax*ax+ay*ay),lo,hi);
                if (Distance(r)>9) continue;
                for(int j=0;j<60;j++) { var m=(l+r)/2; if(Distance(m)>9) l=m; else r=m; }
                expected=r; break;
            }
            var actual=ContactTime.First(rocket,ship);
            Assert.Equal(expected.HasValue,actual.HasValue);
            if(expected.HasValue) Assert.InRange(Math.Abs(actual!.Value-expected.Value),0,1e-10);
        }
    }
}
```

<a id="collision-fixes"></a>
## 26.12.2026 · Исправления P2.1 и P2.2

Первоначальный вердикт Rework, результаты и обе диагностические пробы сохранены выше. Сначала добавлены постоянные тесты на исходной реализации. Из первых восьми случаев пять упали. Девятый случай добавлен при повторном ревью и воспроизвёл остаточное проявление P2.1 до окончательной правки.

### P2.1 · Погрешность расстояния и касания

[Вертикальный выстрел](../tests/SpaceFleets.Integration.Tests/CollisionTests.cs#L16) при высоте 200 прошёл, при 2 × 10¹⁵ цель ошибочно выбыла. При переносе вдоль X на 10¹⁵ [проверки горизонтального пролёта](../tests/SpaceFleets.BattleEngine.Tests/ContactTimeTests.cs#L75) вместо промаха при зазоре 0,5 получили контакты в моменты 0, 0,413 и 1.

Причиной был единый допуск по наибольшей абсолютной координате. Теперь [ContactTime](../src/SpaceFleets.BattleEngine/ContactTime.cs#L23) оценивает погрешности осей независимо. На концах отрезка учитывается вклад каждой координаты в квадрат расстояния. Для дискриминанта используется проекция на нормаль к относительному движению.

Первый вариант прошёл восемь проверок. Дополнительный тест со смещением вдоль пути 0,125 и поперечным зазором 0,001 выявил ложный контакт в начале. Оценка первого порядка становилась слишком большой в сравнении с локальной геометрией. Теперь оценка по каждой оси ограничена R√ε, где R — сумма радиусов, ε — разница между 1 и следующим double. Квадрат каждой такой поправки ограничен εR². После правки проверены промахи с обоими зазорами и точные касания. Ограничение не восстанавливает различия координат, уже потерянные при представлении входа в double.

### P2.2 · Включительная граница группы

[Тест двух движущихся целей](../tests/SpaceFleets.BattleEngine.Tests/CollisionResolverTests.cs#L92) до исправления получил одну потерю вместо двух при точном интервале 10⁻⁹. При множителях 0,999 и 1,001 поведение соответствовало ожиданиям. Из-за округления верхняя граница была на одно представимое значение ниже второго времени.

В [CollisionResolver](../src/SpaceFleets.BattleEngine/CollisionResolver.cs#L56) граница округляется наружу один раз через Math.BitIncrement. Это допускает одно соседнее значение double сверх вычисленной суммы. Отсчёт по-прежнему идёт от первого контакта действующих объектов. Последующие пары не продлевают окно. Проверены две, две и одна потери соответственно, однократное уничтожение ракеты и одинаковые события при обратном обходе целей.

### Проверки

Windows, SDK 10.0.402 x86, Release, DOTNET_PROCESSOR_COUNT=4. После исправления повторно выполнены обе пробы из исходного ревью. Прошли 2/2 и 5/5, включая 20 000 сравнений с независимым расчётом и 36 перестановок. Временные файлы удалены до полной сборки.

```powershell
dotnet test tests/SpaceFleets.BattleEngine.Tests -c Release --no-restore -m:1 --filter "FullyQualifiedName~TranslatingAlongFlight|FullyQualifiedName~TangentContactsInclude"
dotnet test tests/SpaceFleets.Integration.Tests -c Release --no-restore -m:1 --filter "FullyQualifiedName~VerticalMissIsIndependent"
dotnet test tests/SpaceFleets.BattleEngine.Tests -c Release --no-restore -m:1
$env:ContinuousIntegrationBuild='true'
dotnet build SpaceFleets.slnx -c Release --no-restore --no-incremental -p:ContinuousIntegrationBuild=true
dotnet format SpaceFleets.slnx --verify-no-changes --no-restore
python3 -m unittest discover -s .github/scripts
python3 .github/scripts/check_coverage_modules.py --results "$env:TEMP/space-fleets-collisions-fix-$([guid]::NewGuid())"
git diff --check develop
python3 .codex/hooks/harness_gate.py verify
```

Прошли все девять новых случаев. В полном прогоне успешны 353/353 теста .NET, включая 113 BattleEngine и 43 интеграционных, и 15/15 тестов скрипта покрытия. Release-сборка без предупреждений и ошибок, форматирование прошло. Каталог `space-fleets-collisions-fix-af29d27a-0878-4a8a-a143-d2a96ba053b3` содержит результаты измерения. Во всех пяти модулях покрыто 100% измеряемых строк и ветвлений. Для BattleEngine это 455/455 и 296/296. Проверки diff и harness_gate завершились с кодом 0. Повторно прошли все 353 теста. Git предупредил о нормализации LF в CRLF для трёх документов.

**Повторное ревью — Ship.** P2.1 и P2.2 закрыты. Независимая статическая проверка после дополнительной правки не выявила блокирующих замечаний. Определение победителя и завершение боя не менялись.
