using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using _Project.DataAccess;
using _Project.Scripts.Const;
using _Project.Scripts.Galaxy.Data;

/// <summary>Генерация имён звёзд/планет/лун на основе каталога префиксов.</summary>
public static class StarNameCatalog
{
    private static readonly Dictionary<int, string> _dynamicEntries = new();
    private static int _nextDynamicId = -1;
    private static string[] _starNames = Array.Empty<string>();
    private static IReadOnlyList<string> _starPrefixes = Array.Empty<string>();
    private static bool _isInitialized;
    public static IReadOnlyList<string> StarNames => _starNames;

    public static bool IsInitialized => _isInitialized;

    public static void Initialize()
    {
        ResetDynamicValuesCore();
        if (CATALOG.StarPrefixes != null && CATALOG.StarPrefixes.Count > 0)
        {
            _starPrefixes = CATALOG.StarPrefixes;
        }
        else
        {
            throw new InvalidOperationException("CATALOG must be loaded before StarNameCatalog.Initialize.");
        }
        _isInitialized = true;
        _starNames = Array.Empty<string>();
    }

    public static bool TryGet(int id, out string value)
    {
        if (id < 0)
        {
            if (_dynamicEntries.TryGetValue(id, out value))
                return true;

            value = string.Empty;
            return false;
        }

        EnsureInitialized();

        EnsurePrefixes(id + 1);

        if (id >= 0 && id < _starNames.Length)
        {
            value = _starNames[id];
            return true;
        }

        value = string.Empty;
        return false;
    }

    public static string Get(int id)
    {
        if (TryGet(id, out var value))
            return value;

        throw new KeyNotFoundException($"StarNameCatalog id {id} was not loaded.");
    }

    public static string GetStarName(int index)
    {
        return GetStarName(index, float.NaN, float.NaN);
    }

    public static string GetStarName(int index, float oldX, float oldY)
    {
        EnsureInitialized();

        if (index < 0)
            throw new ArgumentOutOfRangeException(nameof(index));

        EnsurePrefixes(index + 1);

        var root = _starNames[index];
        return ComposeStarName(root, oldX, oldY);
    }

    public static bool TryGetStarName(int index, float oldX, float oldY, out string value)
    {
        if (!IsInitialized || index < 0)
        {
            value = string.Empty;
            return false;
        }

        EnsurePrefixes(index + 1);

        value = ComposeStarName(_starNames[index], oldX, oldY);
        return true;
    }

    public static int RegisterDynamicValue(string value)
    {
        EnsureInitialized();

        if (string.IsNullOrWhiteSpace(value))
            return int.MinValue;

        var id = _nextDynamicId--;
        _dynamicEntries[id] = value;
        return id;
    }

    public static void ResetDynamicValues()
    {
        ResetDynamicValuesCore();
    }

    // Учитываем готовые имена даже на тех звёздах, которые сценарий заселит позже.
    internal static void PrepareStarNames(StarSys[] map)
    {
        EnsureInitialized();
        _starNames = Array.Empty<string>();
        EnsurePrefixes(map.Length);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { NameKey(GalaxyConstants.CentralBlackHoleName) };
        foreach (var zone in CATALOG.ConstellationNames) used.Add(NameKey(zone.Text));
        foreach (var owner in CATALOG.FractionsById.Values)
        {
            used.Add(NameKey(owner.Name));
            foreach (var name in owner.StarNames.Concat(owner.PlanetNames).Concat(owner.MoonNames))
                used.Add(NameKey(name));
        }

        // Индекс 0 занимает чёрная дыра. При совпадении меняем только префикс, сохраняя координаты.
        for (int i = 1; i < map.Length; i++)
        {
            string root = _starNames[i];
            int attempt = 0;
            while (!used.Add(NameKey(ComposeStarName(_starNames[i], map[i].OldX, map[i].OldY))))
            {
                attempt++;
                // Даже если все префиксы с этими координатами заняты, звезда получит своё имя.
                _starNames[i] = attempt < _starPrefixes.Count
                    ? Prefix(i + attempt)
                    : root + "-" + (attempt - _starPrefixes.Count + 1).ToString(CultureInfo.InvariantCulture);
            }
        }
    }

    // Слитное и раздельное написание одного имени считаем совпадением.
    internal static string NameKey(string name) =>
        string.Concat(name.Where(c => !char.IsWhiteSpace(c))).Normalize();

    private static string Prefix(int index)
    {
        var value = _starPrefixes[index % _starPrefixes.Count];
        return string.IsNullOrWhiteSpace(value) ? "STAR" : value.Trim();
    }

    // Дополнительный запрос по индексу не должен сбрасывать выбор, сделанный для карты.
    private static void EnsurePrefixes(int requiredCount)
    {
        int first = _starNames.Length;
        if (requiredCount <= first) return;
        Array.Resize(ref _starNames, requiredCount);
        for (int i = first; i < requiredCount; i++) _starNames[i] = Prefix(i);
    }

    public static string ComposePlanetName(string starName, int planetIndex)
    {
        if (string.IsNullOrWhiteSpace(starName))
            return string.Empty;

        var suffix = BuildPlanetSuffix(planetIndex);
        return $"{starName} {suffix}";
    }

    public static string ComposeMoonName(string planetName, int planetIndex, int moonIndex)
    {
        if (string.IsNullOrWhiteSpace(planetName))
            return string.Empty;

        var suffix = BuildPlanetSuffix(planetIndex);
        return $"{planetName} {suffix} {moonIndex + 1}";
    }

    private static void ResetDynamicValuesCore()
    {
        _dynamicEntries.Clear();
        _nextDynamicId = -1;
    }

    private static string BuildPlanetSuffix(int planetIndex)
    {
        // Astronomical convention: star = "a", planets start from "b".
        var number = planetIndex + 2; // planetIndex 0 -> column 2 -> 'b'
        Span<char> buffer = stackalloc char[8];
        int pos = buffer.Length;

        while (number > 0)
        {
            number--;
            buffer[--pos] = (char)('a' + (number % 26));
            number /= 26;
        }

        return new string(buffer[pos..]);
    }

    private static void EnsureInitialized()
    {
        if (!_isInitialized)
            throw new InvalidOperationException("StarNameCatalog.Initialize must be called before accessing data.");
    }

    private static string ComposeStarName(string root, float oldX, float oldY)
    {
        root = string.IsNullOrWhiteSpace(root) ? "STAR" : root.Trim();

        if (!IsUsableCoordinate(oldX) || !IsUsableCoordinate(oldY))
            return root;

        var x = FormatCoordinate(oldX);
        var y = FormatCoordinate(oldY);

        if (x == null || y == null)
            return root;

        return $"{root}-{x}{y}";
    }

    private static string FormatCoordinate(float coord)
    {
        if (!IsUsableCoordinate(coord))
            return null;

        var rounded = (int)Math.Round(coord, MidpointRounding.AwayFromZero);
        rounded = Math.Abs(rounded) % 100;

        return rounded.ToString("00", CultureInfo.InvariantCulture);
    }

    private static bool IsUsableCoordinate(float coord) => !float.IsNaN(coord) && !float.IsInfinity(coord);
}
