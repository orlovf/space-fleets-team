# Стек и проверки

Команда приняла C# и .NET 10 22.11.2026. Общий `Directory.Build.props` задаёт `net10.0`, nullable и предупреждения как ошибки. В `global.json` указаны базовая версия SDK `10.0.100` и политика `latestFeature`. [Решение F-01](../DECISIONS.md) · [Свойства сборки](../../../Directory.Build.props) · [SDK](../../../global.json)

Текущее решение содержит `SpaceFleets.Contracts`, `SpaceFleets.Matchmaking`, `SpaceFleets.BattleInit`, `SpaceFleets.BattleEngine`, `SpaceFleets.LocalHost` и их тестовые проекты. Версии xUnit, адаптера VSTest, Microsoft.NET.Test.Sdk и Coverlet закреплены в файлах тестовых проектов. LocalHost связывает BattleInit и BattleEngine для [передачи сессии и опроса ботов](../CONTRACTS.md#f04-session), использует Contracts и Matchmaking для [подтверждения завершения](../CONTRACTS.md#f04-termination). Проекты добавляются по мере реализации соответствующего этапа. [Решение .NET](../../../SpaceFleets.slnx) · [Дорожная карта](../ROADMAP.md)

Отдельный проект [SpaceFleets.Integration.Tests](../../../tests/SpaceFleets.Integration.Tests/SpaceFleets.Integration.Tests.csproj) связывает реальные Matchmaking, BattleInit, LocalHost и BattleEngine в тестах. Matchmaking, BattleInit и BattleEngine ссылаются только на Contracts. Для отдельного запуска из корня выполните `dotnet test tests/SpaceFleets.Integration.Tests -c Release`.

Из корня репозитория сборку и тесты запускает `python3 .codex/hooks/harness_gate.py verify`. CI требует 100% покрытия измеряемых строк и ветвлений каждого производственного модуля. Проверка читает свежие отчёты OpenCover после Release-сборки. Модуль без измеряемых ветвлений проходит проверку ветвлений при счёте `0/0`. [CI](../../../.github/workflows/ci.yml) · [Проверка покрытия](../../../.github/scripts/check_coverage_modules.py)
