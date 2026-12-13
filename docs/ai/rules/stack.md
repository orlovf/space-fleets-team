# Стек и проверки

Команда приняла C# и .NET 10 22.11.2026. Общий `Directory.Build.props` задаёт `net10.0`, nullable и предупреждения как ошибки. В `global.json` указаны базовая версия SDK `10.0.100` и политика `latestFeature`. [Решение F-01](../DECISIONS.md) · [Свойства сборки](../../../Directory.Build.props) · [SDK](../../../global.json)

Текущее решение содержит `SpaceFleets.Contracts` и `SpaceFleets.Contracts.Tests`. В тестовом проекте версии xUnit, адаптера VSTest, Microsoft.NET.Test.Sdk и Coverlet закреплены в проектном файле. Матчмейкинг, инициализация и боевой цикл используют Contracts как общую границу. Проекты добавляются по мере реализации соответствующего этапа. [Решение .NET](../../../SpaceFleets.slnx) · [Тестовый проект](../../../tests/SpaceFleets.Contracts.Tests/SpaceFleets.Contracts.Tests.csproj) · [Дорожная карта](../ROADMAP.md)

Из корня репозитория сборку и тесты запускает `python3 .codex/hooks/harness_gate.py verify`. CI требует 100% покрытия измеряемых строк и ветвлений каждого производственного модуля. Проверка читает свежие отчёты OpenCover после Release-сборки. Модуль без измеряемых ветвлений проходит проверку ветвлений при счёте `0/0`. [CI](../../../.github/workflows/ci.yml) · [Проверка покрытия](../../../.github/scripts/check_coverage_modules.py)
