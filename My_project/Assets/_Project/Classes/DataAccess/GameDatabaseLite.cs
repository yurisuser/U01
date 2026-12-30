using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Text;
using Mono.Data.Sqlite;
using UnityEngine;
using _Project.Scripts.NPC.Fraction;
using _Project.Industry.Recipes;
using _Project.Items;

namespace _Project.DataAccess
{
    /// <summary>Обёртка над SQLite для чтения каталогов предметов и кораблей.</summary>
    public static class GameDatabaseLite
    {
        private const string RelativePath = "Data/game.db";
        private const string SqliteHeader = "SQLite format 3\0";
        private static string _fullPath;
        private static IReadOnlyList<CatalogItem> _items;
        private static IReadOnlyList<CatalogWeapon> _weapons;
        private static IReadOnlyList<CatalogQuest> _quest;
        private static IReadOnlyList<CatalogEngine> _engines;
        private static IReadOnlyList<CatalogScanner> _scanners;
        private static IReadOnlyList<CatalogShield> _shields;
        private static IReadOnlyList<CatalogShip> _ships;
        private static IReadOnlyList<CatalogFraction> _fractions;
        private static IReadOnlyList<CatalogConstellationName> _constellationNames;
        private static IReadOnlyList<Recipe> _recipes;

        /// <summary>Возвращает каталог производственных рецептов из базы.</summary>
        public static IReadOnlyList<Recipe> GetRecipes(bool forceReload = false)
        {
            if (!forceReload && _recipes != null)
                return _recipes;

            var itemsByKey = new Dictionary<string, CatalogItem>(StringComparer.Ordinal);
            foreach (var item in GetItems(forceReload))
                itemsByKey.Add(item.Key, item);

            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"SELECT id, key, display_name, description, faction_id, type, cycle_turns,
input_1_key, input_1_amount, input_2_key, input_2_amount, input_3_key, input_3_amount,
input_4_key, input_4_amount, input_5_key, input_5_amount, input_6_key, input_6_amount,
output_1_key, output_1_amount, output_2_key, output_2_amount, output_3_key, output_3_amount,
output_4_key, output_4_amount, output_5_key, output_5_amount, output_6_key, output_6_amount
FROM recipes ORDER BY id";

            var list = new List<Recipe>();
            using (var reader = cmd.ExecuteReader())
            {
                while (reader.Read())
                {
                    list.Add(new Recipe
                    {
                        Id = reader.GetInt32(0),
                        Key = reader.GetString(1),
                        Name = reader.GetString(2),
                        Description = reader.IsDBNull(3) ? string.Empty : reader.GetString(3),
                        FactionId = reader.GetInt32(4),
                        Type = ParseRecipeType(reader.GetString(5), reader.GetString(1)),
                        CycleTurns = reader.GetInt32(6),
                        Inputs = ReadRecipeStacks(reader, 7, itemsByKey, reader.GetString(1)),
                        Outputs = ReadRecipeStacks(reader, 19, itemsByKey, reader.GetString(1)),
                    });
                }
            }

            ReadInputRates(cmd, list, itemsByKey);
            _recipes = list;
            return list;
        }

        // Сопоставляем норму с товаром, чтобы перестановка входов в рецепте не изменила расчёт.
        private static void ReadInputRates(IDbCommand cmd, List<Recipe> recipes,
            Dictionary<string, CatalogItem> itemsByKey)
        {
            var byId = new Dictionary<int, Recipe>();
            foreach (var recipe in recipes) byId.Add(recipe.Id, recipe);
            cmd.CommandText = "SELECT recipe_id, item_key, basis, per_units FROM recipe_input_rates";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var recipe = byId[reader.GetInt32(0)];
                var item = itemsByKey[reader.GetString(1)];
                int index = Array.FindIndex(recipe.Inputs, part => part.Id == item.Id);
                if (index < 0 || recipe.Type != ERecipeType.Extraction)
                    throw new InvalidOperationException($"Норма не соответствует рецепту {recipe.Key}: {item.Key}");
                recipe.InputRates ??= new RecipeInputRate[recipe.Inputs.Length];
                recipe.InputRates[index] = new RecipeInputRate(reader.GetInt32(3), reader.GetString(2) == "output");
            }
            foreach (var recipe in recipes)
                if (recipe.InputRates != null && Array.Exists(recipe.InputRates, rate => rate.PerUnits <= 0))
                    throw new InvalidOperationException($"Не все входы рецепта {recipe.Key} имеют норму.");
        }

        /// <summary>Возвращает список items из базы (с кешированием).</summary>
        public static IReadOnlyList<CatalogItem> GetItems(bool forceReload = false)
        {
            if (!forceReload && _items != null) return _items;
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT id, key, name, description, img, price, isMineable, isIndustrial, isConsumable, isLootOnly, peak_orbit, orbit_spread, metallicity_factor, peak_orbit_norm, orbit_spread_norm, weight, stackable, max_stack, cargo_type FROM items ORDER BY id";

            var list = new List<CatalogItem>();
            using (var reader = cmd.ExecuteReader())
            {
                int cargoTypeColumn = reader.GetOrdinal("cargo_type");
                while (reader.Read())
                {
                    var id = reader.GetInt32(0);
                    var key = reader.GetString(1);
                    var name = reader.GetString(2);
                    var description = reader.IsDBNull(3) ? string.Empty : reader.GetString(3);
                    var img = reader.IsDBNull(4) ? string.Empty : reader.GetString(4);
                    var price = (float)reader.GetDouble(5);
                    var isMineable = reader.GetInt32(6) != 0;
                    var isIndustrial = reader.GetInt32(7) != 0;
                    if (isMineable && isIndustrial)
                        throw new InvalidOperationException($"Item #{id} \"{name}\" помечен и как добываемый, и как промышленный. Флаги должны быть взаимоисключающими.");
                    var isConsumable = reader.GetInt32(8) != 0;
                    var isLootOnly = reader.GetInt32(9) != 0;
                    var peakOrbit = (float)reader.GetDouble(10);
                    var orbitSpread = (float)reader.GetDouble(11);
                    var metallicityFactor = (float)reader.GetDouble(12);
                    var peakOrbitNorm = reader.IsDBNull(13) ? 0f : (float)reader.GetDouble(13);
                    var orbitSpreadNorm = reader.IsDBNull(14) ? 0f : (float)reader.GetDouble(14);
                    var weight = (float)reader.GetDouble(15);
                    var stackable = reader.GetInt32(16) != 0;
                    var maxStack = reader.GetInt32(17);
                    list.Add(new CatalogItem(
                        id, key, name, description, img, price,
                        isMineable, isIndustrial, isConsumable, isLootOnly,
                        peakOrbit, orbitSpread, metallicityFactor, peakOrbitNorm, orbitSpreadNorm,
                        weight, stackable, maxStack, (ECargoType)reader.GetInt32(cargoTypeColumn)));
                }
            }

            _items = list;
            return list;
        }

        /// <summary>Возвращает список оружия из базы (с кешированием).</summary>
        public static IReadOnlyList<CatalogWeapon> GetWeapons(bool forceReload = false)
        {
            if (!forceReload && _weapons != null) return _weapons;
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT id, key, display_name, description, price, weight, stackable, max_stack, tech_level, power_use, cpu_use, damage, rate_per_second, range FROM \"eq-weapons\" ORDER BY id";

            var list = new List<CatalogWeapon>();
            using (var reader = cmd.ExecuteReader())
            {
                while (reader.Read())
                {
                    var id = reader.GetInt32(0);
                    var key = reader.GetString(1);
                    var displayName = reader.GetString(2);
                    var description = reader.GetString(3);
                    var price = reader.GetInt32(4);
                    var weight = (float)reader.GetDouble(5);
                    var stackable = reader.GetInt32(6) != 0;
                    var maxStack = reader.GetInt32(7);
                    var techLevel = reader.GetInt32(8);
                    var powerUse = (float)reader.GetDouble(9);
                    var cpuUse = (float)reader.GetDouble(10);
                    var damage = (float)reader.GetDouble(11);
                    var ratePerSecond = (float)reader.GetDouble(12);
                    var range = (float)reader.GetDouble(13);
                    list.Add(new CatalogWeapon(id, key, displayName, description, price, weight, stackable, maxStack, techLevel, powerUse, cpuUse, damage, ratePerSecond, range));
                }
            }

            _weapons = list;
            return list;
        }


        /// <summary>Возвращает список квестовых предметов из базы (с кешированием).</summary>
        public static IReadOnlyList<CatalogQuest> GetQuest(bool forceReload = false)
        {
            if (!forceReload && _quest != null) return _quest;
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT id, key, display_name, description, price, weight, stackable, max_stack FROM quest ORDER BY id";

            var list = new List<CatalogQuest>();
            using (var reader = cmd.ExecuteReader())
            {
                while (reader.Read())
                {
                    var id = reader.GetInt32(0);
                    var key = reader.GetString(1);
                    var displayName = reader.GetString(2);
                    var description = reader.GetString(3);
                    var price = reader.GetInt32(4);
                    var weight = (float)reader.GetDouble(5);
                    var stackable = reader.GetInt32(6) != 0;
                    var maxStack = reader.GetInt32(7);
                    list.Add(new CatalogQuest(id, key, displayName, description, price, weight, stackable, maxStack));
                }
            }

            _quest = list;
            return list;
        }

        /// <summary>Возвращает список двигателей из базы (с кешированием).</summary>
        public static IReadOnlyList<CatalogEngine> GetEngines(bool forceReload = false)
        {
            if (!forceReload && _engines != null) return _engines;
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT id, key, display_name, description, price, weight, stackable, max_stack, tech_level, power_use, cpu_use, speed FROM \"eq-engines\" ORDER BY id";

            var list = new List<CatalogEngine>();
            using (var reader = cmd.ExecuteReader())
            {
                while (reader.Read())
                {
                    var id = reader.GetInt32(0);
                    var key = reader.GetString(1);
                    var displayName = reader.GetString(2);
                    var description = reader.GetString(3);
                    var price = reader.GetInt32(4);
                    var weight = (float)reader.GetDouble(5);
                    var stackable = reader.GetInt32(6) != 0;
                    var maxStack = reader.GetInt32(7);
                    var techLevel = reader.GetInt32(8);
                    var powerUse = (float)reader.GetDouble(9);
                    var cpuUse = (float)reader.GetDouble(10);
                    var speed = (float)reader.GetDouble(11);
                    list.Add(new CatalogEngine(id, key, displayName, description, price, weight, stackable, maxStack, techLevel, powerUse, cpuUse, speed));
                }
            }

            _engines = list;
            return list;
        }

        /// <summary>Возвращает список сканеров из базы (с кешированием).</summary>
        public static IReadOnlyList<CatalogScanner> GetScanners(bool forceReload = false)
        {
            if (!forceReload && _scanners != null) return _scanners;
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT id, key, display_name, description, price, weight, stackable, max_stack, tech_level, power_use, cpu_use, radius FROM \"eq-scanners\" ORDER BY id";

            var list = new List<CatalogScanner>();
            using (var reader = cmd.ExecuteReader())
            {
                while (reader.Read())
                {
                    var id = reader.GetInt32(0);
                    var key = reader.GetString(1);
                    var displayName = reader.GetString(2);
                    var description = reader.GetString(3);
                    var price = reader.GetInt32(4);
                    var weight = (float)reader.GetDouble(5);
                    var stackable = reader.GetInt32(6) != 0;
                    var maxStack = reader.GetInt32(7);
                    var techLevel = reader.GetInt32(8);
                    var powerUse = (float)reader.GetDouble(9);
                    var cpuUse = (float)reader.GetDouble(10);
                    var radius = (float)reader.GetDouble(11);
                    list.Add(new CatalogScanner(id, key, displayName, description, price, weight, stackable, maxStack, techLevel, powerUse, cpuUse, radius));
                }
            }

            _scanners = list;
            return list;
        }

        /// <summary>Возвращает список щитов из базы (с кешированием).</summary>
        public static IReadOnlyList<CatalogShield> GetShields(bool forceReload = false)
        {
            if (!forceReload && _shields != null) return _shields;
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT id, key, display_name, description, price, weight, stackable, max_stack, tech_level, power_use, cpu_use, radius, volume, regen FROM \"eq-shields\" ORDER BY id";

            var list = new List<CatalogShield>();
            using (var reader = cmd.ExecuteReader())
            {
                while (reader.Read())
                {
                    var id = reader.GetInt32(0);
                    var key = reader.GetString(1);
                    var displayName = reader.GetString(2);
                    var description = reader.GetString(3);
                    var price = reader.GetInt32(4);
                    var weight = (float)reader.GetDouble(5);
                    var stackable = reader.GetInt32(6) != 0;
                    var maxStack = reader.GetInt32(7);
                    var techLevel = reader.GetInt32(8);
                    var powerUse = (float)reader.GetDouble(9);
                    var cpuUse = (float)reader.GetDouble(10);
                    var radius = (float)reader.GetDouble(11);
                    var volume = (float)reader.GetDouble(12);
                    var regen = (float)reader.GetDouble(13);
                    list.Add(new CatalogShield(id, key, displayName, description, price, weight, stackable, maxStack, techLevel, powerUse, cpuUse, radius, volume, regen));
                }
            }

            _shields = list;
            return list;
        }

        /// <summary>Возвращает список кораблей из базы (с кешированием).</summary>
        public static IReadOnlyList<CatalogShip> GetShips(bool forceReload = false)
        {
            if (!forceReload && _ships != null) return _ships;
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT id, key, display_name, description, hp, warp_speed, metric_speed, agility, acceleration, prefab_size, prefab_name, weapon_slots, cargo FROM ships ORDER BY id";

            var list = new List<CatalogShip>();
            using (var reader = cmd.ExecuteReader())
            {
                while (reader.Read())
                {
                    var id = reader.GetInt32(0);
                    var key = reader.GetString(1);
                    var displayName = reader.GetString(2);
                    var description = reader.GetString(3);
                    var hp = reader.GetInt32(4);
                    var warpSpeed = (float)reader.GetDouble(5);
                    var metricSpeed = (float)reader.GetDouble(6);
                    var agility = (float)reader.GetDouble(7);
                    var acceleration = (float)reader.GetDouble(8);
                    var prefabSize = (float)reader.GetDouble(9);
                    var prefabName = reader.GetString(10);
                    var weaponSlots = Convert.ToByte(reader.GetInt32(11));
                    var cargoSize = reader.IsDBNull(12) ? 0 : reader.GetInt32(12);
                    list.Add(new CatalogShip(id, key, displayName, description, hp, warpSpeed, metricSpeed, agility, acceleration, prefabSize, prefabName, weaponSlots, cargoSize));
                }
            }

            _ships = list;
            return list;
        }

        /// <summary>Возвращает список фракций из базы (с кешированием).</summary>
        public static IReadOnlyList<CatalogFraction> GetFractions(bool forceReload = false)
        {
            if (!forceReload && _fractions != null) return _fractions;
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT id, name, bio, politic, color, home_sector, home_constellation_id, symbol, description FROM f_fractions ORDER BY id";

            var list = new List<CatalogFraction>();
            using (var reader = cmd.ExecuteReader())
            {
                while (reader.Read())
                {
                    var id = reader.GetInt32(0);
                    var name = reader.GetString(1);
                    var bio = reader.GetString(2);
                    var politic = reader.GetString(3);
                    var color = reader.GetString(4);
                    var homeSector = reader.GetInt32(5);
                    var homeConstellationId = reader.GetInt32(6);
                    var symbol = reader.GetString(7);
                    var description = reader.GetString(8);
                    var fractionType = EFractionTypes.Regular; // БД пока не хранит тип, используем дефолт
                    list.Add(new CatalogFraction(
                        id,
                        name,
                        bio,
                        politic,
                        color,
                        homeSector,
                        homeConstellationId,
                        fractionType,
                        symbol,
                        description,
                        Array.Empty<string>(),
                        Array.Empty<string>(),
                        Array.Empty<string>(),
                        null));
                }
            }

            _fractions = list;
            return list;
        }

        /// <summary>Возвращает список имён созвездий из базы (с кешированием).</summary>
        public static IReadOnlyList<CatalogConstellationName> GetConstellationNames(bool forceReload = false)
        {
            if (!forceReload && _constellationNames != null) return _constellationNames;
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT id, text FROM a_contellations_names ORDER BY id";

            var list = new List<CatalogConstellationName>();
            using (var reader = cmd.ExecuteReader())
            {
                while (reader.Read())
                {
                    var id = reader.GetInt32(0);
                    var text = reader.GetString(1);
                    list.Add(new CatalogConstellationName(id, text));
                }
            }

            _constellationNames = list;
            return list;
        }

        internal static IDbConnection OpenConnection()
        {
            var path = ResolvePath();
            EnsureDatabase(path);
            var conn = new SqliteConnection($"URI=file:{path}");
            conn.Open();
            return conn;
        }

        private static string ResolvePath()
        {
            if (!string.IsNullOrEmpty(_fullPath)) return _fullPath;
            var p = Path.Combine(Application.dataPath, RelativePath);
            var dir = Path.GetDirectoryName(p);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            _fullPath = p;
            return p;
        }

        private static void EnsureDatabase(string path)
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

            var isValidSqlite = File.Exists(path) && IsSqliteFile(path);
            if (!isValidSqlite)
            {
                if (File.Exists(path)) File.Delete(path);
                using (var conn = new SqliteConnection($"URI=file:{path}"))
                {
                    conn.Open(); // creates file
                }
            }

            using var connection = new SqliteConnection($"URI=file:{path}");
            connection.Open();
            EnsureEquipmentTablesRenamed(connection);
            CreateSchema(connection);
            EnsureShipColumns(connection);
            EnsureWeaponsSchema(connection);
            EnsureItemsTableRenamed(connection);
            EnsureEquipmentColumns(connection);
            EnsureItemColumns(connection);
            EnsureItemKeys(connection);
            EnsureCargoTypes(connection);
            EnsureRecipesSchema(connection);
            SeedDefaults(connection);
        }

        private static ERecipeType ParseRecipeType(string type, string recipeKey)
        {
            if (Enum.TryParse(type, true, out ERecipeType result) && result != ERecipeType.None)
                return result;

            throw new InvalidOperationException($"Рецепт '{recipeKey}' содержит неизвестный тип '{type}'.");
        }

        private static _Project.Items.ItemStack[] ReadRecipeStacks(
            IDataRecord reader,
            int firstColumn,
            IReadOnlyDictionary<string, CatalogItem> itemsByKey,
            string recipeKey)
        {
            var stacks = new List<_Project.Items.ItemStack>();
            for (var index = 0; index < 6; index++)
            {
                var keyColumn = firstColumn + index * 2;
                if (reader.IsDBNull(keyColumn))
                    continue;

                var itemKey = reader.GetString(keyColumn);
                var amount = reader.GetInt32(keyColumn + 1);
                if (string.IsNullOrWhiteSpace(itemKey) || amount <= 0)
                    throw new InvalidOperationException($"Рецепт '{recipeKey}' содержит некорректный слот ресурсов.");
                if (!itemsByKey.TryGetValue(itemKey, out var item))
                    throw new InvalidOperationException($"Рецепт '{recipeKey}' ссылается на неизвестный предмет '{itemKey}'.");

                stacks.Add(new _Project.Items.ItemStack(
                    new _Project.Items.ItemKey(_Project.Items.EItemType.Item, item.Id), amount));
            }

            return stacks.ToArray();
        }

        private static bool IsSqliteFile(string path)
        {
            try
            {
                using var fs = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                if (fs.Length < SqliteHeader.Length) return false;
                Span<byte> buffer = stackalloc byte[SqliteHeader.Length];
                var read = fs.Read(buffer);
                if (read < SqliteHeader.Length) return false;
                var header = Encoding.ASCII.GetString(buffer);
                return header == SqliteHeader;
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }

        private static void EnsureEquipmentTablesRenamed(IDbConnection connection)
        {
            RenameTableIfNeeded(connection, "weapons", "eq-weapons");
            RenameTableIfNeeded(connection, "engines", "eq-engines");
            RenameTableIfNeeded(connection, "scanners", "eq-scanners");
            RenameTableIfNeeded(connection, "shields", "eq-shields");
        }

        private static void RenameTableIfNeeded(IDbConnection connection, string oldName, string newName)
        {
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT name FROM sqlite_master WHERE type='table' AND name=@name";
            var param = cmd.CreateParameter();
            param.ParameterName = "@name";
            param.Value = oldName;
            cmd.Parameters.Add(param);
            var oldExists = cmd.ExecuteScalar() != null;

            cmd.Parameters.Clear();
            param = cmd.CreateParameter();
            param.ParameterName = "@name";
            param.Value = newName;
            cmd.Parameters.Add(param);
            var newExists = cmd.ExecuteScalar() != null;

            if (!oldExists || newExists)
                return;

            cmd.Parameters.Clear();
            cmd.CommandText = $"ALTER TABLE \"{oldName}\" RENAME TO \"{newName}\"";
            cmd.ExecuteNonQuery();
        }

        private static void CreateSchema(IDbConnection connection)
        {
            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS ""eq-weapons"" (
    id INTEGER PRIMARY KEY,
    key TEXT NOT NULL UNIQUE,
    display_name TEXT NOT NULL,
    description TEXT NOT NULL,
    price INTEGER NOT NULL DEFAULT 0,
    weight REAL NOT NULL DEFAULT 1,
    stackable BOOLEAN NOT NULL DEFAULT 0 CHECK (stackable IN (0,1)),
    max_stack INTEGER NOT NULL DEFAULT 1,
    tech_level INTEGER NOT NULL DEFAULT 1,
    power_use REAL NOT NULL DEFAULT 0,
    cpu_use REAL NOT NULL DEFAULT 0,
    damage REAL NOT NULL,
    rate_per_second REAL NOT NULL,
    range REAL NOT NULL
);
CREATE TABLE IF NOT EXISTS quest (
    id INTEGER PRIMARY KEY,
    key TEXT NOT NULL UNIQUE,
    display_name TEXT NOT NULL,
    description TEXT NOT NULL,
    price INTEGER NOT NULL DEFAULT 0,
    weight REAL NOT NULL DEFAULT 1,
    stackable BOOLEAN NOT NULL DEFAULT 1 CHECK (stackable IN (0,1)),
    max_stack INTEGER NOT NULL DEFAULT 1
);
CREATE TABLE IF NOT EXISTS ""eq-engines"" (
    id INTEGER PRIMARY KEY,
    key TEXT NOT NULL UNIQUE,
    display_name TEXT NOT NULL,
    description TEXT NOT NULL,
    price INTEGER NOT NULL DEFAULT 0,
    weight REAL NOT NULL DEFAULT 1,
    stackable BOOLEAN NOT NULL DEFAULT 0 CHECK (stackable IN (0,1)),
    max_stack INTEGER NOT NULL DEFAULT 1,
    tech_level INTEGER NOT NULL DEFAULT 1,
    power_use REAL NOT NULL DEFAULT 0,
    cpu_use REAL NOT NULL DEFAULT 0,
    speed REAL NOT NULL DEFAULT 0
);
CREATE TABLE IF NOT EXISTS ""eq-scanners"" (
    id INTEGER PRIMARY KEY,
    key TEXT NOT NULL UNIQUE,
    display_name TEXT NOT NULL,
    description TEXT NOT NULL,
    price INTEGER NOT NULL DEFAULT 0,
    weight REAL NOT NULL DEFAULT 1,
    stackable BOOLEAN NOT NULL DEFAULT 0 CHECK (stackable IN (0,1)),
    max_stack INTEGER NOT NULL DEFAULT 1,
    tech_level INTEGER NOT NULL DEFAULT 1,
    power_use REAL NOT NULL DEFAULT 0,
    cpu_use REAL NOT NULL DEFAULT 0,
    radius REAL NOT NULL DEFAULT 0
);
CREATE TABLE IF NOT EXISTS ""eq-shields"" (
    id INTEGER PRIMARY KEY,
    key TEXT NOT NULL UNIQUE,
    display_name TEXT NOT NULL,
    description TEXT NOT NULL,
    price INTEGER NOT NULL DEFAULT 0,
    weight REAL NOT NULL DEFAULT 1,
    stackable BOOLEAN NOT NULL DEFAULT 0 CHECK (stackable IN (0,1)),
    max_stack INTEGER NOT NULL DEFAULT 1,
    tech_level INTEGER NOT NULL DEFAULT 1,
    power_use REAL NOT NULL DEFAULT 0,
    cpu_use REAL NOT NULL DEFAULT 0,
    radius REAL NOT NULL DEFAULT 0,
    volume REAL NOT NULL DEFAULT 0,
    regen REAL NOT NULL DEFAULT 0
);
CREATE TABLE IF NOT EXISTS ships (
    id INTEGER PRIMARY KEY,
    key TEXT NOT NULL UNIQUE,
    display_name TEXT NOT NULL,
    description TEXT NOT NULL,
    hp INTEGER NOT NULL,
    warp_speed REAL NOT NULL,
    metric_speed REAL NOT NULL,
    agility REAL NOT NULL,
    power REAL NOT NULL DEFAULT 0,
    cpu REAL NOT NULL DEFAULT 0,
    acceleration REAL NOT NULL DEFAULT 0,
    prefab_size REAL NOT NULL DEFAULT 1,
    prefab_name TEXT NOT NULL DEFAULT '',
    weapon_slots INTEGER NOT NULL,
    shield_slots INTEGER NOT NULL DEFAULT 0,
    engine_slots INTEGER NOT NULL DEFAULT 0,
    cargo INTEGER NOT NULL DEFAULT 200
);
CREATE TABLE IF NOT EXISTS f_fractions (
    id INTEGER PRIMARY KEY,
    name TEXT NOT NULL,
    bio TEXT NOT NULL,
    politic TEXT NOT NULL,
    color TEXT NOT NULL,
    home_sector INTEGER NOT NULL DEFAULT 0,
    home_constellation_id INTEGER NOT NULL DEFAULT 0,
    symbol TEXT NOT NULL,
    description TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS a_contellations_names (
    id INTEGER PRIMARY KEY,
    text TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS items (
    id INTEGER PRIMARY KEY,
    key TEXT NOT NULL UNIQUE,
    name TEXT NOT NULL,
    description TEXT,
    img TEXT,
    price REAL NOT NULL DEFAULT 0,
    isMineable INTEGER NOT NULL DEFAULT 0 CHECK (isMineable IN (0,1)),
    isIndustrial INTEGER NOT NULL DEFAULT 0 CHECK (isIndustrial IN (0,1)),
    isConsumable INTEGER NOT NULL DEFAULT 0 CHECK (isConsumable IN (0,1)),
    isLootOnly INTEGER NOT NULL DEFAULT 0 CHECK (isLootOnly IN (0,1)),
    peak_orbit REAL NOT NULL DEFAULT 0,
    orbit_spread REAL NOT NULL DEFAULT 0,
    metallicity_factor REAL NOT NULL DEFAULT 1,
    peak_orbit_norm REAL NOT NULL DEFAULT 0,
    orbit_spread_norm REAL NOT NULL DEFAULT 0,
    weight REAL NOT NULL DEFAULT 1,
    stackable BOOLEAN NOT NULL DEFAULT 1 CHECK (stackable IN (0,1)),
    max_stack INTEGER NOT NULL DEFAULT 1
);
CREATE TABLE IF NOT EXISTS recipes (
    id INTEGER PRIMARY KEY,
    key TEXT NOT NULL UNIQUE,
    display_name TEXT NOT NULL,
    description TEXT NOT NULL DEFAULT '',
    faction_id INTEGER NOT NULL DEFAULT 0,
    type TEXT NOT NULL,
    cycle_turns INTEGER NOT NULL DEFAULT 1 CHECK (cycle_turns > 0),
    input_1_key TEXT, input_1_amount INTEGER NOT NULL DEFAULT 0,
    input_2_key TEXT, input_2_amount INTEGER NOT NULL DEFAULT 0,
    input_3_key TEXT, input_3_amount INTEGER NOT NULL DEFAULT 0,
    input_4_key TEXT, input_4_amount INTEGER NOT NULL DEFAULT 0,
    input_5_key TEXT, input_5_amount INTEGER NOT NULL DEFAULT 0,
    input_6_key TEXT, input_6_amount INTEGER NOT NULL DEFAULT 0,
    output_1_key TEXT, output_1_amount INTEGER NOT NULL DEFAULT 0,
    output_2_key TEXT, output_2_amount INTEGER NOT NULL DEFAULT 0,
    output_3_key TEXT, output_3_amount INTEGER NOT NULL DEFAULT 0,
    output_4_key TEXT, output_4_amount INTEGER NOT NULL DEFAULT 0,
    output_5_key TEXT, output_5_amount INTEGER NOT NULL DEFAULT 0,
    output_6_key TEXT, output_6_amount INTEGER NOT NULL DEFAULT 0
);
";
            cmd.ExecuteNonQuery();
        }

        private static void EnsureShipColumns(IDbConnection connection)
        {
            var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var cmd = connection.CreateCommand())
            {
                cmd.CommandText = "PRAGMA table_info(ships)";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                    existing.Add(reader.GetString(1));
            }

            if (!existing.Contains("metric_speed") || !existing.Contains("warp_speed"))
            {
                using var tx = connection.BeginTransaction(); // Обе скорости переносим атомарно, сохраняя прежние значения.
                using var migrate = connection.CreateCommand();
                migrate.Transaction = tx;
                if (!existing.Contains("metric_speed") && existing.Contains("max_speed"))
                {
                    migrate.CommandText = "ALTER TABLE ships RENAME COLUMN max_speed TO metric_speed";
                    migrate.ExecuteNonQuery();
                }

                if (!existing.Contains("warp_speed"))
                {
                    migrate.CommandText = "ALTER TABLE ships ADD COLUMN warp_speed REAL NOT NULL DEFAULT 0";
                    migrate.ExecuteNonQuery();
                    migrate.CommandText = "UPDATE ships SET warp_speed = metric_speed"; // Старую скорость копируем только при первом добавлении поля.
                    migrate.ExecuteNonQuery();
                }
                tx.Commit();
            }

            using var alter = connection.CreateCommand();
            if (!existing.Contains("cargo"))
            {
                alter.CommandText = "ALTER TABLE ships ADD COLUMN cargo INTEGER NOT NULL DEFAULT 200";
                alter.ExecuteNonQuery();
            }

            if (!existing.Contains("acceleration"))
            {
                alter.CommandText = "ALTER TABLE ships ADD COLUMN acceleration REAL NOT NULL DEFAULT 0";
                alter.ExecuteNonQuery();
            }

            if (!existing.Contains("power"))
            {
                alter.CommandText = "ALTER TABLE ships ADD COLUMN power REAL NOT NULL DEFAULT 0";
                alter.ExecuteNonQuery();
            }

            if (!existing.Contains("cpu"))
            {
                alter.CommandText = "ALTER TABLE ships ADD COLUMN cpu REAL NOT NULL DEFAULT 0";
                alter.ExecuteNonQuery();
            }

            if (!existing.Contains("prefab_size"))
            {
                alter.CommandText = "ALTER TABLE ships ADD COLUMN prefab_size REAL NOT NULL DEFAULT 1";
                alter.ExecuteNonQuery();
            }

            if (!existing.Contains("prefab_name"))
            {
                alter.CommandText = "ALTER TABLE ships ADD COLUMN prefab_name TEXT NOT NULL DEFAULT ''";
                alter.ExecuteNonQuery();
            }

            if (!existing.Contains("shield_slots"))
            {
                alter.CommandText = "ALTER TABLE ships ADD COLUMN shield_slots INTEGER NOT NULL DEFAULT 0";
                alter.ExecuteNonQuery();
            }

            if (!existing.Contains("engine_slots"))
            {
                alter.CommandText = "ALTER TABLE ships ADD COLUMN engine_slots INTEGER NOT NULL DEFAULT 0";
                alter.ExecuteNonQuery();
            }
        }

        private static void EnsureItemsTableRenamed(IDbConnection connection)
        {
            RenameTableIfNeeded(connection, "sku", "items");
        }

        private static void EnsureWeaponsSchema(IDbConnection connection)
        {
            var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var schemaCmd = connection.CreateCommand())
            {
                schemaCmd.CommandText = "PRAGMA table_info(\"eq-weapons\")";
                using var reader = schemaCmd.ExecuteReader();
                while (reader.Read())
                    existing.Add(reader.GetString(1));
            }

            if (existing.Count == 0)
                return;

            if (existing.Contains("item_id") || !existing.Contains("key") || !existing.Contains("display_name") || !existing.Contains("description"))
            {
                using var tx = connection.BeginTransaction();
                using var cmd = connection.CreateCommand();
                cmd.Transaction = tx;

                cmd.CommandText = @"
CREATE TABLE ""eq-weapons_new"" (
    id INTEGER PRIMARY KEY,
    key TEXT NOT NULL UNIQUE,
    display_name TEXT NOT NULL,
    description TEXT NOT NULL,
    price INTEGER NOT NULL DEFAULT 0,
    weight REAL NOT NULL DEFAULT 1,
    stackable BOOLEAN NOT NULL DEFAULT 0 CHECK (stackable IN (0,1)),
    max_stack INTEGER NOT NULL DEFAULT 1,
    tech_level INTEGER NOT NULL DEFAULT 1,
    damage REAL NOT NULL,
    rate_per_second REAL NOT NULL,
    range REAL NOT NULL
);";
                cmd.ExecuteNonQuery();

                cmd.CommandText = "SELECT name FROM sqlite_master WHERE type='table' AND name='items'";
                var hasItems = cmd.ExecuteScalar() != null;

                if (existing.Contains("item_id") && hasItems)
                {
                    cmd.CommandText = @"
INSERT INTO ""eq-weapons_new"" (id, key, display_name, description, price, weight, stackable, max_stack, tech_level, damage, rate_per_second, range)
SELECT w.item_id, i.key, i.display_name, i.description, i.price, i.weight, i.stackable, i.max_stack, 1, w.damage, w.rate_per_second, w.range
FROM ""eq-weapons"" w
JOIN items i ON i.id = w.item_id;";
                }
                else
                {
                    var idExpr = existing.Contains("id") ? "id" : "item_id";
                    var keyExpr = existing.Contains("key") ? "key" : "'weapon_' || " + idExpr;
                    var nameExpr = existing.Contains("display_name") ? "display_name" : "'Weapon ' || " + idExpr;
                    var descExpr = existing.Contains("description") ? "description" : "''";
                    var priceExpr = existing.Contains("price") ? "price" : "0";
                    var weightExpr = existing.Contains("weight") ? "weight" : "1";
                    var stackExpr = existing.Contains("stackable") ? "stackable" : "0";
                    var maxStackExpr = existing.Contains("max_stack") ? "max_stack" : "1";

                    cmd.CommandText = $@"
INSERT INTO ""eq-weapons_new"" (id, key, display_name, description, price, weight, stackable, max_stack, tech_level, damage, rate_per_second, range)
SELECT {idExpr}, {keyExpr}, {nameExpr}, {descExpr}, {priceExpr}, {weightExpr}, {stackExpr}, {maxStackExpr}, 1, damage, rate_per_second, range
FROM ""eq-weapons"";";
                }
                cmd.ExecuteNonQuery();

                cmd.CommandText = "DROP TABLE \"eq-weapons\";";
                cmd.ExecuteNonQuery();

                cmd.CommandText = "ALTER TABLE \"eq-weapons_new\" RENAME TO \"eq-weapons\";";
                cmd.ExecuteNonQuery();

                tx.Commit();
                return;
            }

            using var alter = connection.CreateCommand();
            if (!existing.Contains("price"))
            {
                alter.CommandText = "ALTER TABLE \"eq-weapons\" ADD COLUMN price INTEGER NOT NULL DEFAULT 0";
                alter.ExecuteNonQuery();
            }

            if (!existing.Contains("weight"))
            {
                alter.CommandText = "ALTER TABLE \"eq-weapons\" ADD COLUMN weight REAL NOT NULL DEFAULT 1";
                alter.ExecuteNonQuery();
            }

            if (!existing.Contains("stackable"))
            {
                alter.CommandText = "ALTER TABLE \"eq-weapons\" ADD COLUMN stackable BOOLEAN NOT NULL DEFAULT 0 CHECK (stackable IN (0,1))";
                alter.ExecuteNonQuery();
            }

            if (!existing.Contains("max_stack"))
            {
                alter.CommandText = "ALTER TABLE \"eq-weapons\" ADD COLUMN max_stack INTEGER NOT NULL DEFAULT 1";
                alter.ExecuteNonQuery();
            }

            if (!existing.Contains("tech_level"))
            {
                alter.CommandText = "ALTER TABLE \"eq-weapons\" ADD COLUMN tech_level INTEGER NOT NULL DEFAULT 1";
                alter.ExecuteNonQuery();
            }

            if (!existing.Contains("power_use"))
            {
                alter.CommandText = "ALTER TABLE \"eq-weapons\" ADD COLUMN power_use REAL NOT NULL DEFAULT 0";
                alter.ExecuteNonQuery();
            }

            if (!existing.Contains("cpu_use"))
            {
                alter.CommandText = "ALTER TABLE \"eq-weapons\" ADD COLUMN cpu_use REAL NOT NULL DEFAULT 0";
                alter.ExecuteNonQuery();
            }
        }

        private static void EnsureEquipmentColumns(IDbConnection connection)
        {
            EnsureColumns(connection, "\"eq-engines\"", new[]
            {
                ("tech_level", "INTEGER NOT NULL DEFAULT 1"),
                ("power_use", "REAL NOT NULL DEFAULT 0"),
                ("cpu_use", "REAL NOT NULL DEFAULT 0"),
                ("speed", "REAL NOT NULL DEFAULT 0")
            });
            EnsureColumns(connection, "\"eq-scanners\"", new[]
            {
                ("tech_level", "INTEGER NOT NULL DEFAULT 1"),
                ("power_use", "REAL NOT NULL DEFAULT 0"),
                ("cpu_use", "REAL NOT NULL DEFAULT 0"),
                ("radius", "REAL NOT NULL DEFAULT 0")
            });
            EnsureColumns(connection, "\"eq-shields\"", new[]
            {
                ("tech_level", "INTEGER NOT NULL DEFAULT 1"),
                ("power_use", "REAL NOT NULL DEFAULT 0"),
                ("cpu_use", "REAL NOT NULL DEFAULT 0"),
                ("radius", "REAL NOT NULL DEFAULT 0"),
                ("volume", "REAL NOT NULL DEFAULT 0"),
                ("regen", "REAL NOT NULL DEFAULT 0")
            });
            EnsureFractionSchema(connection);
        }

        private static void EnsureFractionSchema(IDbConnection connection)
        {
            var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var cmd = connection.CreateCommand())
            {
                cmd.CommandText = "PRAGMA table_info(f_fractions)";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                    existing.Add(reader.GetString(1));
            }

            if (existing.Contains("home_constellation_id"))
                return;

            using var tx = connection.BeginTransaction();
            using var cmdCreate = connection.CreateCommand();
            cmdCreate.Transaction = tx;
            cmdCreate.CommandText = @"
CREATE TABLE IF NOT EXISTS f_fractions_new (
    id INTEGER PRIMARY KEY,
    name TEXT NOT NULL,
    bio TEXT NOT NULL,
    politic TEXT NOT NULL,
    color TEXT NOT NULL,
    home_sector INTEGER NOT NULL DEFAULT 0,
    home_constellation_id INTEGER NOT NULL DEFAULT 0,
    symbol TEXT NOT NULL,
    description TEXT NOT NULL
);";
            cmdCreate.ExecuteNonQuery();

            using var cmdCopy = connection.CreateCommand();
            cmdCopy.Transaction = tx;
            cmdCopy.CommandText = @"
INSERT INTO f_fractions_new (id, name, bio, politic, color, home_sector, home_constellation_id, symbol, description)
SELECT id, name, bio, politic, color, home_sector, 0, symbol, description
FROM f_fractions;";
            cmdCopy.ExecuteNonQuery();

            using var cmdDrop = connection.CreateCommand();
            cmdDrop.Transaction = tx;
            cmdDrop.CommandText = "DROP TABLE f_fractions;";
            cmdDrop.ExecuteNonQuery();

            using var cmdRename = connection.CreateCommand();
            cmdRename.Transaction = tx;
            cmdRename.CommandText = "ALTER TABLE f_fractions_new RENAME TO f_fractions;";
            cmdRename.ExecuteNonQuery();

            tx.Commit();
        }

        private static void EnsureItemColumns(IDbConnection connection)
        {
            EnsureColumns(connection, "items", new[]
            {
                ("peak_orbit", "REAL NOT NULL DEFAULT 0"),
                ("orbit_spread", "REAL NOT NULL DEFAULT 0"),
                ("metallicity_factor", "REAL NOT NULL DEFAULT 1"),
                ("peak_orbit_norm", "REAL NOT NULL DEFAULT 0"),
                ("orbit_spread_norm", "REAL NOT NULL DEFAULT 0"),
                ("isLootOnly", "INTEGER NOT NULL DEFAULT 0 CHECK (isLootOnly IN (0,1))"),
                ("weight", "REAL NOT NULL DEFAULT 1"),
                ("stackable", "BOOLEAN NOT NULL DEFAULT 1 CHECK (stackable IN (0,1))"),
                ("max_stack", "INTEGER NOT NULL DEFAULT 1")
            });
        }

        // Старые базы дополняем один раз. В дальнейшем категорию задаёт каталог.
        private static void EnsureCargoTypes(IDbConnection connection)
        {
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM pragma_table_info('items') WHERE name = 'cargo_type'";
            if (Convert.ToInt32(cmd.ExecuteScalar()) != 0) return;
            using var tx = connection.BeginTransaction();
            cmd.Transaction = tx;
            cmd.CommandText = $@"
ALTER TABLE items ADD COLUMN cargo_type INTEGER NOT NULL DEFAULT {(int)ECargoType.Solid}
CHECK(cargo_type IN ({(int)ECargoType.Solid}, {(int)ECargoType.Liquid}, {(int)ECargoType.Gas}));
UPDATE items SET cargo_type={(int)ECargoType.Liquid} WHERE key IN ('hydrocarbons','industrial_chemicals');
UPDATE items SET cargo_type={(int)ECargoType.Gas} WHERE key IN ('reactive_gases','atmospheric_gases','noble_gases');";
            cmd.ExecuteNonQuery();
            tx.Commit();
        }

        private static void EnsureItemKeys(IDbConnection connection)
        {
            EnsureColumns(connection, "items", new[] { ("key", "TEXT NOT NULL DEFAULT ''") });

            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
UPDATE items SET key = 'inorganic_carbon' WHERE id = 1 AND TRIM(key) = '';
UPDATE items SET key = 'reactive_gases' WHERE id = 2 AND TRIM(key) = '';
UPDATE items SET key = 'atmospheric_gases' WHERE id = 3 AND TRIM(key) = '';
UPDATE items SET key = 'hydrocarbons' WHERE id = 4 AND TRIM(key) = '';
UPDATE items SET key = 'noble_gases' WHERE id = 5 AND TRIM(key) = '';
UPDATE items SET key = 'ice' WHERE id = 6 AND TRIM(key) = '';
UPDATE items SET key = 'reactive_metals' WHERE id = 7 AND TRIM(key) = '';
UPDATE items SET key = 'heavy_metals' WHERE id = 8 AND TRIM(key) = '';
UPDATE items SET key = 'precious_metals' WHERE id = 9 AND TRIM(key) = '';
UPDATE items SET key = 'structural_metals' WHERE id = 10 AND TRIM(key) = '';
UPDATE items SET key = 'high_tech_metals' WHERE id = 11 AND TRIM(key) = '';
UPDATE items SET key = 'minerals' WHERE id = 12 AND TRIM(key) = '';
UPDATE items SET key = 'radioactive_elements' WHERE id = 13 AND TRIM(key) = '';
UPDATE items SET key = 'salts' WHERE id = 14 AND TRIM(key) = '';
UPDATE items SET key = 'alloys' WHERE id = 501 AND TRIM(key) = '';
UPDATE items SET key = 'ceramics' WHERE id = 502 AND TRIM(key) = '';
UPDATE items SET key = 'industrial_chemicals' WHERE id = 503 AND TRIM(key) = '';
UPDATE items SET key = 'fertilizers' WHERE id = 504 AND TRIM(key) = '';
UPDATE items SET key = 'item_' || id WHERE TRIM(key) = '';
CREATE UNIQUE INDEX IF NOT EXISTS ix_items_key ON items(key);";
            cmd.ExecuteNonQuery();
        }

        private static void EnsureRecipesSchema(IDbConnection connection)
        {
            var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var cmd = connection.CreateCommand())
            {
                cmd.CommandText = "PRAGMA table_info(recipes)";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                    columns.Add(reader.GetString(1));
            }

            if (columns.Contains("key") && columns.Contains("faction_id"))
                return;

            using var tx = connection.BeginTransaction();
            using var cmdDrop = connection.CreateCommand();
            cmdDrop.Transaction = tx;
            cmdDrop.CommandText = "DROP TABLE IF EXISTS recipe_inputs; DROP TABLE IF EXISTS recipe_outputs; DROP TABLE IF EXISTS recipes;";
            cmdDrop.ExecuteNonQuery();

            using var cmdCreate = connection.CreateCommand();
            cmdCreate.Transaction = tx;
            cmdCreate.CommandText = @"
CREATE TABLE recipes (
    id INTEGER PRIMARY KEY, key TEXT NOT NULL UNIQUE, display_name TEXT NOT NULL,
    description TEXT NOT NULL DEFAULT '', faction_id INTEGER NOT NULL DEFAULT 0,
    type TEXT NOT NULL, cycle_turns INTEGER NOT NULL DEFAULT 1 CHECK (cycle_turns > 0),
    input_1_key TEXT, input_1_amount INTEGER NOT NULL DEFAULT 0, input_2_key TEXT, input_2_amount INTEGER NOT NULL DEFAULT 0,
    input_3_key TEXT, input_3_amount INTEGER NOT NULL DEFAULT 0, input_4_key TEXT, input_4_amount INTEGER NOT NULL DEFAULT 0,
    input_5_key TEXT, input_5_amount INTEGER NOT NULL DEFAULT 0, input_6_key TEXT, input_6_amount INTEGER NOT NULL DEFAULT 0,
    output_1_key TEXT, output_1_amount INTEGER NOT NULL DEFAULT 0, output_2_key TEXT, output_2_amount INTEGER NOT NULL DEFAULT 0,
    output_3_key TEXT, output_3_amount INTEGER NOT NULL DEFAULT 0, output_4_key TEXT, output_4_amount INTEGER NOT NULL DEFAULT 0,
    output_5_key TEXT, output_5_amount INTEGER NOT NULL DEFAULT 0, output_6_key TEXT, output_6_amount INTEGER NOT NULL DEFAULT 0
);";
            cmdCreate.ExecuteNonQuery();
            tx.Commit();
        }

        private static void EnsureColumns(IDbConnection connection, string table, (string Name, string Sql)[] columns)
        {
            var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var cmd = connection.CreateCommand())
            {
                cmd.CommandText = $"PRAGMA table_info({table})";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                    existing.Add(reader.GetString(1));
            }

            using var alter = connection.CreateCommand();
            foreach (var col in columns)
            {
                if (existing.Contains(col.Name))
                    continue;
                alter.CommandText = $"ALTER TABLE {table} ADD COLUMN {col.Name} {col.Sql}";
                alter.ExecuteNonQuery();
            }
        }

        private static void SeedDefaults(IDbConnection connection)
        {
            using var tx = connection.BeginTransaction();
            using var cmd = connection.CreateCommand();
            cmd.Transaction = tx;

            cmd.CommandText = @"
INSERT OR IGNORE INTO ""eq-weapons"" (id, key, display_name, description, price, weight, stackable, max_stack, tech_level, power_use, cpu_use, damage, rate_per_second, range) VALUES
    (1, 'laser_basic', 'Базовый лазер', 'Старый образец корабельного лазера.', 100, 1, 0, 1, 1, 5, 2, 12.0, 1.5, 50.0),
    (2, 'railgun_mk1', 'Рельсотрон MK1', 'Пробивает броню, но стреляет медленно.', 300, 1, 0, 1, 2, 8, 3, 35.0, 0.5, 120.0);

INSERT OR IGNORE INTO quest (id, key, display_name, description, price, weight, stackable, max_stack) VALUES
    (1, 'test_quest', 'Тестовый квестовый предмет', 'Квестовый предмет для проверки.', 0, 0.5, 1, 10);

INSERT OR IGNORE INTO ""eq-engines"" (id, key, display_name, description, price, weight, stackable, max_stack, tech_level, power_use, cpu_use, speed) VALUES
    (1, 'test_engine', 'Тестовый двигатель', 'Двигатель для проверки.', 200, 5, 0, 1, 1, 10, 4, 10.0);

INSERT OR IGNORE INTO ""eq-scanners"" (id, key, display_name, description, price, weight, stackable, max_stack, tech_level, power_use, cpu_use, radius) VALUES
    (1, 'test_scanner', 'Тестовый сканер', 'Сканер для проверки.', 150, 2, 0, 1, 1, 3, 6, 100.0);

INSERT OR IGNORE INTO ""eq-shields"" (id, key, display_name, description, price, weight, stackable, max_stack, tech_level, power_use, cpu_use, radius, volume, regen) VALUES
    (1, 'test_shield', 'Тестовый щит', 'Щит для проверки.', 250, 4, 0, 1, 1, 7, 5, 25.0, 300.0, 5.0);

INSERT OR IGNORE INTO ships (id, key, display_name, description, hp, warp_speed, metric_speed, agility, power, cpu, acceleration, prefab_size, prefab_name, weapon_slots, shield_slots, engine_slots) VALUES
    (1, 'scout', 'Разведчик', 'Лёгкий корабль для быстрых рейдов.', 150, 28.0, 28.0, 0.8, 50, 40, 0, 1.0, '', 2, 1, 1),
    (2, 'frigate', 'Фрегат', 'Универсальный боевой корабль.', 420, 18.0, 18.0, 0.5, 120, 90, 0, 1.0, '', 4, 2, 1);

INSERT OR IGNORE INTO a_contellations_names (id, text) VALUES
    (1, 'Viverra'),
    (2, 'Genetta'),
    (3, 'Meles'),
    (4, 'Taxus'),
    (5, 'Sciurus'),
    (6, 'Erinaceus'),
    (7, 'Talpa'),
    (8, 'Castor'),
    (9, 'Fiber'),
    (10, 'Lepusculus'),
    (11, 'Capreolus'),
    (12, 'Alces'),
    (13, 'Oryx'),
    (14, 'Saiga'),
    (15, 'Camelus'),
    (16, 'Dromedarius'),
    (17, 'Hystrix'),
    (18, 'Lagopus'),
    (19, 'Perdix'),
    (20, 'Coturnix'),
    (21, 'Phasianus'),
    (22, 'Numida'),
    (23, 'Ardeola'),
    (24, 'Ciconia'),
    (25, 'Ibis'),
    (26, 'Phaethon'),
    (27, 'Sula'),
    (28, 'Larus'),
    (29, 'Sternula'),
    (30, 'Fulmarus'),
    (31, 'Gannetum'),
    (32, 'Delphinulus'),
    (33, 'Phoca'),
    (34, 'Monachus'),
    (35, 'Echinus'),
    (36, 'Ostrea'),
    (37, 'Mytilus'),
    (38, 'Cancerinus'),
    (39, 'Astacus'),
    (40, 'Homarus'),
    (41, 'Sepiola'),
    (42, 'Loligo'),
    (43, 'Nautilus'),
    (44, 'Concha'),
    (45, 'Pecten'),
    (46, 'Spatula'),
    (47, 'Dolabra'),
    (48, 'Falx'),
    (49, 'Scalprum'),
    (50, 'Forfex'),
    (51, 'Forceps'),
    (52, 'Pincerna'),
    (53, 'Follis'),
    (54, 'Tuba'),
    (55, 'Tympanum'),
    (56, 'Cornu'),
    (57, 'Fistula'),
    (58, 'Tibia'),
    (59, 'Cithara'),
    (60, 'Barbiton'),
    (61, 'Sistrum'),
    (62, 'Cymbalum'),
    (63, 'Phiala'),
    (64, 'Amphora'),
    (65, 'Urna'),
    (66, 'Dolium'),
    (67, 'Cruxellus'),
    (68, 'Cingulum'),
    (69, 'Annulus'),
    (70, 'Monile'),
    (71, 'Fibula'),
    (72, 'Spatha'),
    (73, 'Hasta'),
    (74, 'Pilum'),
    (75, 'Sagitta'),
    (76, 'Cuspis'),
    (77, 'Apex'),
    (78, 'Vertex'),
    (79, 'Angulus'),
    (80, 'Arcusculus'),
    (81, 'Porta'),
    (82, 'Vallum'),
    (83, 'Turricula'),
    (84, 'Arx'),
    (85, 'Monsculus'),
    (86, 'Rupes'),
    (87, 'Saxum'),
    (88, 'Petra'),
    (89, 'Insula'),
    (90, 'Isthmus'),
    (91, 'Fretum'),
    (92, 'Sinus'),
    (93, 'Promontorium'),
    (94, 'Lacus'),
    (95, 'Rivus'),
    (96, 'Flumen'),
    (97, 'Unda'),
    (98, 'Nimbus'),
    (99, 'Nubes'),
    (100, 'Ventus'),
    (101, 'Aurora'),
    (102, 'Umbra'),
    (103, 'Lumen'),
    (104, 'Radius');

INSERT OR IGNORE INTO recipes
    (id, key, display_name, description, faction_id, type, cycle_turns, output_1_key, output_1_amount)
VALUES
    (1, 'extract_structural_metals', 'Добыча конструкционных металлов', 'Базовый цикл добычи конструкционных металлов из доступного депозита.', 0, 'Extraction', 1, 'structural_metals', 750),
    (2, 'extract_minerals', 'Добыча минералов', 'Базовый цикл добычи минералов из доступного депозита.', 0, 'Extraction', 1, 'minerals', 1000),
    (3, 'extract_reactive_metals', 'Добыча активных металлов', 'Базовый цикл добычи активных металлов из доступного депозита.', 0, 'Extraction', 1, 'reactive_metals', 500),
    (4, 'extract_ice', 'Добыча льда', 'Базовый цикл добычи льда из доступного депозита.', 0, 'Extraction', 1, 'ice', 1200);

INSERT OR IGNORE INTO recipes
    (id, key, display_name, description, faction_id, type, cycle_turns,
     input_1_key, input_1_amount, input_2_key, input_2_amount, output_1_key, output_1_amount)
VALUES
    (101, 'smelt_alloys', 'Выплавка промышленных сплавов', 'Первичная плавка конструкционных и тяжёлых металлов.', 0, 'Smelting', 1, 'structural_metals', 3, 'heavy_metals', 2, 'alloys', 1),
    (102, 'manufacture_ceramics', 'Производство керамики', 'Переработка минералов и льда в техническую керамику.', 0, 'Manufacturing', 1, 'minerals', 3, 'ice', 2, 'ceramics', 1),
    (103, 'synthesize_industrial_chemicals', 'Синтез промышленных химикатов', 'Переработка активных металлов и солей в базовые химические реагенты.', 0, 'Chemistry', 1, 'reactive_metals', 3, 'salts', 2, 'industrial_chemicals', 1),
    (104, 'synthesize_fertilizers', 'Синтез удобрений', 'Производство удобрений из промышленных химикатов и атмосферных газов.', 0, 'Chemistry', 1, 'industrial_chemicals', 2, 'atmospheric_gases', 2, 'fertilizers', 1);

/*
INSERT OR IGNORE INTO recipes (id, name, description, type, cycle_turns) VALUES
    (1, 'Добыча конструкционных металлов', 'Базовый цикл добычи конструкционных металлов из доступного депозита.', 1, 1),
    (2, 'Добыча минералов', 'Базовый цикл добычи минералов из доступного депозита.', 1, 1),
    (3, 'Добыча активных металлов', 'Базовый цикл добычи активных металлов из доступного депозита.', 1, 1),
    (4, 'Добыча льда', 'Базовый цикл добычи льда из доступного депозита.', 1, 1),
    (101, 'Выплавка промышленных сплавов', 'Первичная плавка конструкционных и тяжёлых металлов.', 3, 1),
    (102, 'Производство керамики', 'Переработка минералов и льда в техническую керамику.', 6, 1),
    (103, 'Синтез промышленных химикатов', 'Переработка активных металлов и солей в базовые химические реагенты.', 4, 1),
    (104, 'Синтез удобрений', 'Производство удобрений из промышленных химикатов и атмосферных газов.', 4, 1);

INSERT OR IGNORE INTO recipe_inputs (recipe_id, item_type, item_id, quantity) VALUES
    (101, 1, 10, 3),
    (101, 1, 8, 2),
    (102, 1, 12, 3),
    (102, 1, 6, 2),
    (103, 1, 7, 3),
    (103, 1, 14, 2),
    (104, 1, 503, 2),
    (104, 1, 3, 2);

INSERT OR IGNORE INTO recipe_outputs (recipe_id, item_type, item_id, quantity) VALUES
    (1, 1, 10, 750),
    (2, 1, 12, 1000),
    (3, 1, 7, 500),
    (4, 1, 6, 1200),
    (101, 1, 501, 1),
    (102, 1, 502, 1),
    (103, 1, 503, 1),
    (104, 1, 504, 1);
*/
";
            cmd.ExecuteNonQuery();
            tx.Commit();
        }
    }
}
