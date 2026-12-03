using SkiaSharp;

namespace Ofd.Font;

/// <summary>
/// 统一字体解析入口。生成期间通过 <see cref="BeginScope"/> 注入选项并收集警告，
/// 避免修改 <see cref="EnvFont"/> 的全局映射。
/// </summary>
public static class FontResolver
{
    private static readonly AsyncLocal<FontResolutionScope?> CurrentScope = new();
    private static readonly Dictionary<string, Font> FallbackCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object FallbackLock = new();

    internal static FontResolutionScope? Current => CurrentScope.Value;

    /// <summary>开始一个生成期解析作用域；嵌套作用域结束后自动恢复上一层。</summary>
    public static FontResolutionScope BeginScope(FontResolutionOptions? options)
    {
        var scope = new FontResolutionScope(options);
        CurrentScope.Value = scope;
        return scope;
    }

    internal static void SetCurrent(FontResolutionScope? scope) => CurrentScope.Value = scope;

    /// <summary>解析字体；未命中时按选项尝试别名、显式回退字体和内置字体。</summary>
    public static Font? Resolve(string? name, string? family, FontResolutionOptions? options = null)
    {
        var effective = options ?? Current?.Options;

        var font = EnvFont.GetFont(name, family);
        if (font != null) return font;

        if (effective?.EnableAliases == true)
        {
            foreach (string alias in EnumerateAliases(name, family, effective))
            {
                font = EnvFont.GetFont(alias);
                if (font != null) return font;
            }
        }

        if (!string.IsNullOrWhiteSpace(effective?.FallbackFontPath))
        {
            string path = effective!.FallbackFontPath!;
            Font? fallback = GetOrCreateFallback(path);
            if (fallback != null)
            {
                Current?.Warn($"字体 {Display(name, family)} 未找到，使用回退字体 {Path.GetFileName(path)}");
                return fallback;
            }
        }

        if (effective?.PreferBuiltinFallback == true)
        {
            Font? builtin = BuiltinFonts.FangSong() ?? BuiltinFonts.NotoSerif();
            if (builtin != null)
            {
                Current?.Warn($"字体 {Display(name, family)} 未找到，使用内置回退字体 {builtin.GetName()}");
                return builtin;
            }
        }

        return null;
    }

    /// <summary>解析字体；仍不可用时使用 EnvFont 当前默认字体，保持旧行为。</summary>
    public static Font? ResolveOrDefault(string? name, string? family, FontResolutionOptions? options = null)
    {
        var font = Resolve(name, family, options);
        if (font != null) return font;

        if (Current?.Options?.EmitFallbackWarnings == true)
            Current.Warn($"字体 {Display(name, family)} 未找到，使用系统默认字体");

        return EnvFont.GetDefaultFont();
    }

    /// <summary>按统一解析结果测量文本。</summary>
    public static TextBounds Measure(string? name, string? family, string str, double size,
        FontResolutionOptions? options = null)
    {
        var font = ResolveOrDefault(name, family, options);
        var typeface = font?.GetFontObj() ?? SKTypeface.Default;

        using var skFont = new SKFont(typeface, (float)size);
        float width = skFont.MeasureText(str);
        var metrics = skFont.Metrics;
        return new TextBounds(width, metrics.Descent - metrics.Ascent + metrics.Leading);
    }

    private static IEnumerable<string> EnumerateAliases(string? name, string? family, FontResolutionOptions options)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (options.AliasOverrides != null)
        {
            foreach (string? key in new[] { name, family })
            {
                if (key == null || !options.AliasOverrides.TryGetValue(key, out var candidates)) continue;
                foreach (string candidate in candidates)
                    if (seen.Add(candidate)) yield return candidate;
            }
        }

        foreach (string? key in new[] { name, family })
        {
            foreach (string candidate in FontAliases.Candidates(key))
                if (seen.Add(candidate)) yield return candidate;
        }
    }

    private static Font? GetOrCreateFallback(string path)
    {
        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
            if (!File.Exists(fullPath)) return null;
        }
        catch
        {
            return null;
        }

        lock (FallbackLock)
        {
            if (FallbackCache.TryGetValue(fullPath, out var cached)) return cached;
            try
            {
                var font = Font.FromFile("GenerationFallback", fullPath);
                FallbackCache[fullPath] = font;
                return font;
            }
            catch
            {
                return null;
            }
        }
    }

    private static string Display(string? name, string? family)
    {
        if (!string.IsNullOrWhiteSpace(name)) return name!;
        if (!string.IsNullOrWhiteSpace(family)) return family!;
        return "(未命名字体)";
    }
}

/// <summary>生成期字体解析作用域，收集回退警告。</summary>
public sealed class FontResolutionScope : IDisposable
{
    private readonly FontResolutionScope? _previous;
    private readonly List<string> _warnings = new();

    internal FontResolutionScope(FontResolutionOptions? options)
    {
        _previous = FontResolver.Current;
        Options = options;
    }

    internal FontResolutionOptions? Options { get; }

    /// <summary>已收集的警告（包内名称，不含绝对路径）。</summary>
    public IReadOnlyList<string> Warnings => _warnings;

    internal void Warn(string message)
    {
        if (Options?.EmitFallbackWarnings == true) _warnings.Add(message);
    }

    public void Dispose() => FontResolver.SetCurrent(_previous);
}
