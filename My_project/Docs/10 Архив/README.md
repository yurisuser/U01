# Архив U01

[Новая карта](../README.md) · [Спецификация](../Спецификация.md) · [Очередь разработки](../08%20Разработка/Реализация.md)

Снимок bf14d4d от 27.12.2026 сохраняет старую структуру Docs и документов из Assets вместе с файлами Unity и иллюстрациями. Оригиналы оставлены без правок. Ссылки из них на код и базы относятся к дереву исходной версии Git. Для поиска по старым номерам строк использовать эти оригиналы. Вложенный «Архив 0.1» ещё старше. Архивные инструкции и указатели этапов в работе не применяются.

## Как разрешены расхождения

- [Варп](../02%20Механики/Движение%20и%20бой.md) допускает манёвр после выхода при наличии маневровых двигателей. Отдельный ход торможения из раннего плана устарел.
- [На станции](../02%20Механики/Станции.md) док работает без очереди и ограничения мест. Требуется реактор. В патрульном запуске производство работает, как показывает [код](../07%20Архитектура/Реализация.md).
- [Выбор источника данных](../07%20Архитектура/Источники%20данных.md) устраняет путаницу с номерами фракций и размером галактики.
- [Три варианта керамики](../04%20Контент/Производственные%20цепочки.md) имеют разный статус. Действующий пример находится в SQLite, два проекта остались материалом для обсуждения.
- [Этапы 1–8](../08%20Разработка/Проверки.md) относятся к Думателю. По общей концепции продолжать из [единого плана](../08%20Разработка/План.md).

## Указатель исходников

Правая колонка ведёт к месту работы над темой. Прежние варианты не переносятся автоматически в действующие правила.

| Подлинник | Рабочая тема |
|---|---|
| [Assets/_Project/Classes/DataAccess/CATALOG_READERS.md](bf14d4d/Assets/_Project/Classes/DataAccess/CATALOG_READERS.md) | [Источники данных](../07%20Архитектура/Источники%20данных.md) |
| [Assets/_Project/Classes/Galaxy/Generation/Constellations/Constellation.md](bf14d4d/Assets/_Project/Classes/Galaxy/Generation/Constellations/Constellation.md) | [Мир и фракции](../03%20Вселенная/Мир%20и%20фракции.md) |
| [Assets/_Project/Classes/Galaxy/Generation/Generation.md](bf14d4d/Assets/_Project/Classes/Galaxy/Generation/Generation.md) | [Источники данных](../07%20Архитектура/Источники%20данных.md) |
| [Assets/_Project/Classes/Industry/Recipes/Recipes.md](bf14d4d/Assets/_Project/Classes/Industry/Recipes/Recipes.md) | [Производственные цепочки](../04%20Контент/Производственные%20цепочки.md) |
| [Assets/_Project/Classes/Items/Equipment/base_equip.md](bf14d4d/Assets/_Project/Classes/Items/Equipment/base_equip.md) | [Корпуса](../08%20Разработка/Корпуса.md) |
| [Assets/_Project/Classes/Items/Equipment/equip_ideas.md](bf14d4d/Assets/_Project/Classes/Items/Equipment/equip_ideas.md) | [Корпуса](../08%20Разработка/Корпуса.md) |
| [Assets/_Project/Classes/Items/ITEMS_ARCHITECTURE.md](bf14d4d/Assets/_Project/Classes/Items/ITEMS_ARCHITECTURE.md) | [Груз](../02%20Механики/Груз.md) |
| [Assets/_Project/Classes/Items/Materials.md](bf14d4d/Assets/_Project/Classes/Items/Materials.md) | [Производственные цепочки](../04%20Контент/Производственные%20цепочки.md) |
| [Assets/_Project/Classes/Items/Resources/Resources.md](bf14d4d/Assets/_Project/Classes/Items/Resources/Resources.md) | [Производственные цепочки](../04%20Контент/Производственные%20цепочки.md) |
| [Assets/_Project/Classes/NPC/Fraction/fractions.md](bf14d4d/Assets/_Project/Classes/NPC/Fraction/fractions.md) | [Мир и фракции](../03%20Вселенная/Мир%20и%20фракции.md) |
| [Assets/_Project/Classes/Ships/Equip/EQUIP_ARCHITECTURE.md](bf14d4d/Assets/_Project/Classes/Ships/Equip/EQUIP_ARCHITECTURE.md) | [Корпуса](../08%20Разработка/Корпуса.md) |
| [Assets/_Project/Classes/Simulation/InterstellarTrade/ГалактическаяТорговляАлгоритмы.md](bf14d4d/Assets/_Project/Classes/Simulation/InterstellarTrade/ГалактическаяТорговляАлгоритмы.md) | [Занятия](../02%20Механики/Занятия.md) |
| [Assets/_Project/Classes/Stations/Stations.md](bf14d4d/Assets/_Project/Classes/Stations/Stations.md) | [Станции](../02%20Механики/Станции.md) |
| [Assets/_Project/Classes/Trade/FractionZoneEconomy_MVP.md](bf14d4d/Assets/_Project/Classes/Trade/FractionZoneEconomy_MVP.md) | [Производственные цепочки](../04%20Контент/Производственные%20цепочки.md) |
| [Assets/_Project/Classes/Trade/Services/GalacticTradeFinder_AdaptiveSearch.md](bf14d4d/Assets/_Project/Classes/Trade/Services/GalacticTradeFinder_AdaptiveSearch.md) | [Торговля и снабжение](../02%20Механики/Торговля%20и%20снабжение.md) |
| [Assets/_Project/Classes/Trade/TradeNotes.md](bf14d4d/Assets/_Project/Classes/Trade/TradeNotes.md) | [Торговля и снабжение](../02%20Механики/Торговля%20и%20снабжение.md) |
| [Docs/AI/AGENTS.md](bf14d4d/Docs/AI/AGENTS.md) | [AGENTS](../AGENTS.md) |
| [Docs/AI/Архив 0.1/AGENTS.md](bf14d4d/Docs/AI/Архив%200.1/AGENTS.md) | [AGENTS](../AGENTS.md) |
| [Docs/AI/Архив 0.1/Концепт игрового ИИ.md](bf14d4d/Docs/AI/Архив%200.1/Концепт%20игрового%20ИИ.md) | [Думатель](../07%20Архитектура/Думатель.md) |
| [Docs/AI/Архив 0.1/Проверка цикла ходов в коде.md](bf14d4d/Docs/AI/Архив%200.1/Проверка%20цикла%20ходов%20в%20коде.md) | [Реализация](../07%20Архитектура/Реализация.md) |
| [Docs/AI/Архив 0.1/Разбор меню X4 — идеи.md](bf14d4d/Docs/AI/Архив%200.1/Разбор%20меню%20X4%20—%20идеи.md) | [На обсуждение](../09%20Идеи/На%20обсуждение.md) |
| [Docs/AI/Архив 0.1/Ревизия схемы игрового ИИ 0.1.md](bf14d4d/Docs/AI/Архив%200.1/Ревизия%20схемы%20игрового%20ИИ%200.1.md) | [Проверки](../08%20Разработка/Проверки.md) |
| [Docs/AI/Архив 0.1/Схема игрового ИИ — версия 0.1.md](bf14d4d/Docs/AI/Архив%200.1/Схема%20игрового%20ИИ%20—%20версия%200.1.md) | [Спецификация](../Спецификация.md) |
| [Docs/AI/Концепт игрового ИИ.md](bf14d4d/Docs/AI/Концепт%20игрового%20ИИ.md) | [Думатель](../07%20Архитектура/Думатель.md) |
| [Docs/AI/План проектирования.md](bf14d4d/Docs/AI/План%20проектирования.md) | [План](../08%20Разработка/План.md) |
| [Docs/AI/Проверка цикла ходов в коде.md](bf14d4d/Docs/AI/Проверка%20цикла%20ходов%20в%20коде.md) | [Реализация](../07%20Архитектура/Реализация.md) |
| [Docs/AI/Разбор меню X4 — идеи.md](bf14d4d/Docs/AI/Разбор%20меню%20X4%20—%20идеи.md) | [На обсуждение](../09%20Идеи/На%20обсуждение.md) |
| [Docs/AI/Схема игрового ИИ — версия 0.1.md](bf14d4d/Docs/AI/Схема%20игрового%20ИИ%20—%20версия%200.1.md) | [Спецификация](../Спецификация.md) |
| [Docs/Textes/Dev.md](bf14d4d/Docs/Textes/Dev.md) | [Думатель](../07%20Архитектура/Думатель.md) |
| [Docs/Textes/Egosoft.txt](bf14d4d/Docs/Textes/Egosoft.txt) | [Задачи](../07%20Архитектура/Задачи.md) |
| [Docs/Textes/Jump Drive.txt](bf14d4d/Docs/Textes/Jump%20Drive.txt) | [Корабли](../02%20Механики/Корабли.md) |
| [Docs/Textes/idea.txt](bf14d4d/Docs/Textes/idea.txt) | [Принципы](../01%20Основы/Принципы.md) |
| [Docs/WarpMovementPlan.md](bf14d4d/Docs/WarpMovementPlan.md) | [Движение и бой](../02%20Механики/Движение%20и%20бой.md) |
| [Docs/decisions.md](bf14d4d/Docs/decisions.md) | [Источники данных](../07%20Архитектура/Источники%20данных.md) |
| [Docs/eq_rename.sql](bf14d4d/Docs/eq_rename.sql) | [Источники данных](../07%20Архитектура/Источники%20данных.md) |
| [Docs/Концепция игры U01.md](bf14d4d/Docs/Концепция%20игры%20U01.md) | [Видение игры](../01%20Основы/Видение%20игры.md) |
