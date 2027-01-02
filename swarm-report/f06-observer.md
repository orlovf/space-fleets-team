# F-06.2 · Наблюдатель и сбор снимков боя

02.01.2027 · ветка `feature/f06-observer` · база `develop` на `7594aa1c7242bd362d06bd97297d508c3ea06591` после [PR #51](https://github.com/orlovf/space-fleets-team/pull/51).

[Запрос](../docs/ai/PROMPTS.md#f06-observer) · [Критерии F-06.2](f06-end-to-end-plan.md#L177) · [Порядок тиков](../docs/ai/DECISIONS.md#f04-working) · [Контракт наблюдения](../docs/ai/CONTRACTS.md#f06-observer).

## Реализация

[BattleObserver](../src/SpaceFleets.LocalHost/BattleObserver.cs) принимает кадры через OnSnapshot, совместимый с Action&lt;BattleSnapshot&gt; в [BattleHost](../src/SpaceFleets.LocalHost/BattleHost.cs). Каждый экземпляр хранит свой словарь по BattleId. GetTrace возвращает неизменяемую BattleTrace с последовательностью Snapshots, начальным Initial, последним Last, финальным Final и накопленными признаками Issues. У неизвестного боя пустая последовательность и нет признаков нарушений. Last доступен в ходе игры. Только Final содержит подтверждение игрового окончания в виде Result.

Наблюдатель хранит ссылки на неизменяемые [BattleSnapshot](../src/SpaceFleets.Contracts/BattleSnapshot.cs). При добавлении ImmutableList разделяет неизменившиеся части списка с прежней версией. Выданная трасса не меняется. На обычном пути добавление стоит O(log N) для N кадров. Поиск исходного номера при повторе или запоздании занимает до O(N) плюс сравнение содержимого одного кадра. В одном бою до 1201 принятого кадра. Хранение ограничено временем жизни наблюдателя, число боёв не ограничено.

| Вход | Результат |
|---|---|
| 0, 1, финал 2 | Сохранены три кадра. Initial имеет номер 0, Last и Final — номер 2. |
| Повтор равной копии любого из трёх | Состав, порядок и диагностика сохраняются. Сравнение структурное, включая вложенные коллекции и [BattleResult](../src/SpaceFleets.Contracts/BattleResult.cs). |
| Другое содержимое сохранённого номера | Conflict, исходный кадр и результат остаются доступны. |
| 0, финал 2, затем 1 | Финал принят с Gap. Поздний кадр отмечен Late, порядок и ранее выданные данные сохранены. |
| Старт с 1 | Gap, Initial отсутствует. |
| Следующий шаг после финала | AfterFinal, продолжения нет. |
| Неверный диапазон тика, чужой BattleId или другой FinalTick в результате | Invalid. Кадр не занимает номер. Без адреса боя или при null вызов отклоняется исключением до записи. |

## Тесты и чувствительность

[Тесты наблюдения](../tests/SpaceFleets.LocalHost.Tests/BattleObserverTests.cs) проверяют пустое чтение, независимость экземпляров, чередование двух боёв, победу и ничью, повтор структурных копий, изменение исходного массива и попытку записи через IList. Ожидаемые кадры собраны из фиксированных ID, координат, времени и явно заданных исходов. [Тесты последовательности](../tests/SpaceFleets.LocalHost.Tests/BattleObserverSequenceTests.cs) проверяют нарушения и сохранность оригинала, финалы на 1 и 1200, все 1201 кадр полного боя и получение одного финала без старта.

Для [проверки чувствительности](f06-end-to-end-plan.md#f06-mutations) в архив базы добавлены три новых файла C# рабочего дерева. Временная копия и TRX находятся в `%TEMP%/f062-mut-793be635-0390-49ed-b57b-35661779339b`. В каждом опыте в BattleObserver.cs внесено одно изменение относительно контроля. Одинаковая команда для всех шести прогонов выбрала по 11 тестов.

```powershell
dotnet test tests/SpaceFleets.LocalHost.Tests -c Release --filter 'FullyQualifiedName~BattleObserver' --results-directory $d --logger "trx;LogFileName=$name.trx"
```

| TRX | Подмена | Упало | Наблюдаемое расхождение |
|---|---|---:|---|
| control | Исходный код | 0 | Прошли 11/11 |
| missing | Не добавлять промежуточный тик 1 | 6 | [Последовательность A](../tests/SpaceFleets.LocalHost.Tests/BattleObserverTests.cs#L82) различается с позиции 1 |
| mixed | Один ключ словаря для всех боёв | 4 | [На тике 2 боя B](../tests/SpaceFleets.LocalHost.Tests/BattleObserverTests.cs#L77) получен ID боя A |
| overwrite | Заменять оригинал при конфликте, сохранив флаг | 2 | [Изменился кадр 0](../tests/SpaceFleets.LocalHost.Tests/BattleObserverSequenceTests.cs#L75), нарушено и сохранение финала |
| wrongFinal | При наличии результата возвращать первый кадр | 4 | [Вместо финала 2](../tests/SpaceFleets.LocalHost.Tests/BattleObserverTests.cs#L84) получен тик 0 |
| restore | Восстановлен исходный код | 0 | Прошли 11/11 |

## Самопроверка и границы

Противоречий с планом и контрактами не обнаружено. Приём последовательный. Движок отвечает за содержание мира и вычисление результата. Наблюдатель проверяет адресацию и хронологию, не запускает команды, не вызывает получателей, не владеет сессией. Новых зависимостей нет. BattleHost, движок, история и общие типы Contracts не менялись. Относительно develop добавлены четыре файла и изменены четыре, удалений нет.

Текущий BattleHost публикует только шаги с 1. В F-06.5 после подключения стартового кадра нужно проверить полную последовательность с 0, равенство Final.Result и GetCompletion(id).Result для сыгранного боя, а также завершение при исключении подписчика. Технический исход не создаёт игровой финал. Сквозная демонстрация относится к F-06.7.

## Команды и результаты

Windows, PowerShell, SDK 10.0.300. Запуск из корня проекта.

```powershell
$env:DOTNET_PROCESSOR_COUNT='2'
$env:Configuration='Release'
$env:ContinuousIntegrationBuild='true'
dotnet restore SpaceFleets.slnx -p:Configuration=Release -p:ContinuousIntegrationBuild=true
dotnet format SpaceFleets.slnx --verify-no-changes --no-restore
dotnet build SpaceFleets.slnx -c Release --no-restore -p:ContinuousIntegrationBuild=true -t:Rebuild -m:1
$d=Join-Path $env:TEMP ('f062-coverage-'+[guid]::NewGuid())
python3 .github/scripts/check_coverage_modules.py --results $d
python3 -m unittest discover -s .github/scripts
```

Restore и форматирование успешны, Release без предупреждений и ошибок. Пройдены 613/613 тестов против 602 до изменений, включая 144 интеграционных. Тесты скрипта покрытия прошли 15/15. TRX и OpenCover сохранены в `%TEMP%/f062-coverage-20df4af8-9494-4d50-975f-19886bed591e`. В каждом модуле покрыты 100% измеряемых строк и ветвлений без новых исключений.

| Модуль | Модульные тесты | Строки | Ветвления |
|---|---:|---:|---:|
| BattleEngine | 216 | 853/853 | 500/500 |
| BattleInit | 129 | 414/414 | 178/178 |
| Contracts | 34 | 213/213 | 178/178 |
| LocalHost | 33 | 336/336 | 200/200 |
| Matchmaking | 57 | 392/392 | 160/160 |

В отдельном процессе на Microsoft.NETCore.App 10.0.8 выполнены `actionlint .github/workflows/ci.yml` (1.7.11, код 0), `dotnet test tests/SpaceFleets.LocalHost.Tests -c Release --no-build --filter 'FullyQualifiedName~BattleObserver'` (11/11) и `python3 .codex/hooks/harness_gate.py verify` (код 0, 613/613 Debug).

## 02.01.2027 · Дополнение после независимого ревью

[Оба замечания P3 закрыты](f06-observer-review.md#f06-observer-p3). Проверены независимые копии непустого Events и сохранение состояния при некорректном кадре в активном и завершённом бою. Число тестов наблюдателя увеличилось с 11 до 14. Новые случаи выявили все шесть подмен. Производственная реализация сохранилась без изменений.

Повторены приведённые выше команды восстановления, форматирования, Release-сборки и проверки покрытия. Предупреждений и ошибок сборки нет. Прошли 616/616 тестов, включая 36 LocalHost и 144 интеграционных, и 15/15 тестов скрипта. Все числители и знаменатели покрытия из таблицы сохранились. Каталог TRX и OpenCover — `%TEMP%/f062-coverage-27745765-f706-46e2-a7e1-12fbce7c3546`.
