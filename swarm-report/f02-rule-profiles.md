# F-02.1. Перенос профилей правил

13.12.2026 · Ветка `feature/f02-rule-profiles` · База `3c358ce` · [PR #5](https://github.com/orlovf/space-fleets-team/pull/5) · 11 новых и 4 изменённых файла. Дата соответствует дате слияния PR по GitHub, не времени отправки запроса Codex. [Журнал промптов](../docs/ai/PROMPTS.md).

Запрос ограничивает перенос типизированными профилями и совместимостью заявок. Источник — коммит `a166ee8` старой ветки `feature/f-02-matchmaking`. Перенесены типы Contracts, структурное равенство и проверка полного снимка. Сценарии выбора, разных версий и отклонения неполных профилей адаптированы из `MatchSelectionTests`.

Правила в исходной реализации совпадают с принятыми решениями при вызове через `MatchmakingService`. Сервис проверял ключи и сортировал их при подаче, а `MatchSelector` брал первый ключ из пересечения. Теперь каталог проверяет ключи и выбирает минимальный общий профиль при любом порядке входных наборов. Один ключ соответствует одному полному снимку. Повторная регистрация эквивалентного снимка разрешена, а конфликтующая отклоняется.

## Проверки

- `dotnet build SpaceFleets.slnx --configuration Release -p:ContinuousIntegrationBuild=true` — без предупреждений и ошибок.
- `python3 .codex/hooks/harness_gate.py verify` — сборка и 14 тестов прошли.
- `Configuration=Release ContinuousIntegrationBuild=true dotnet format SpaceFleets.slnx --verify-no-changes --no-restore` — прошла.
- `python3 .github/scripts/check_coverage_modules.py --results /tmp/space-fleets-ci.T4KZXk3g-results` — прошла на свежих OpenCover-отчётах, все 14 тестов прошли. В Contracts покрыты 24 из 24 строк и 18 из 18 ветвлений. В Matchmaking покрыты 50 из 50 строк и 46 из 46 ветвлений.
- Первые раздельные запуски форматирования и сбора покрытия встретили ограничения локальных каналов связи. Повторный запуск в одной команде прошёл обе проверки.
