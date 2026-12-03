using System.Reflection;
using System.Text.RegularExpressions;
using ForgeLauncher.ViewModels;

namespace ForgeLauncher.Core.Tests;

/// <summary>
/// WPF binds some properties two-way by default (TextBox.Text, ProgressBar.Value, ...). Binding one
/// of those to a view-model property without a public setter throws at runtime, so catch it here.
/// </summary>
public static class XamlBindingTests
{
    private static readonly Dictionary<string, string[]> TwoWayByDefault = new()
    {
        ["ProgressBar"] = ["Value"],
        ["Slider"] = ["Value"],
        ["ScrollBar"] = ["Value"],
        ["TextBox"] = ["Text"],
        ["ComboBox"] = ["SelectedItem", "SelectedValue", "SelectedIndex", "Text"],
        ["ListBox"] = ["SelectedItem", "SelectedValue", "SelectedIndex"],
        ["DataGrid"] = ["SelectedItem", "SelectedValue", "SelectedIndex"],
        ["TabControl"] = ["SelectedItem", "SelectedValue", "SelectedIndex"],
        ["CheckBox"] = ["IsChecked"],
        ["RadioButton"] = ["IsChecked"],
        ["ToggleButton"] = ["IsChecked"],
        ["Expander"] = ["IsExpanded"],
        ["Run"] = ["Text"],
    };

    [Test]
    public static void TwoWayBindings_TargetWritableProperties()
    {
        var appDir = FindAppDir();
        var vmProps = typeof(MainViewModel).Assembly.GetTypes()
            .SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            .GroupBy(p => p.Name)
            .ToDictionary(g => g.Key, g => g.ToList());

        var problems = new List<string>();
        var checkedCount = 0;
        foreach (var file in Directory.EnumerateFiles(appDir, "*.xaml", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")) continue;
            var xaml = File.ReadAllText(file);
            foreach (Match element in Regex.Matches(xaml, @"<(\w+)\b([^>]*)>", RegexOptions.Singleline))
            {
                if (!TwoWayByDefault.TryGetValue(element.Groups[1].Value, out var attrs)) continue;
                foreach (var attr in attrs)
                {
                    var binding = Regex.Match(element.Groups[2].Value, attr + "=\"\\{Binding ([^}]*)\\}\"");
                    if (!binding.Success) continue;
                    var body = binding.Groups[1].Value;
                    if (body.Contains("Mode=OneWay") || body.Contains("Mode=OneTime")) continue;

                    var path = body.Split(',')[0].Trim();
                    if (path.StartsWith("Path=")) path = path[5..];
                    var leaf = path.Split('.').Last();
                    checkedCount++;
                    if (!vmProps.TryGetValue(leaf, out var props))
                    {
                        problems.Add($"{Path.GetFileName(file)}: {element.Groups[1].Value}.{attr} -> {path} (no such view-model property)");
                        continue;
                    }
                    if (props.All(p => p.SetMethod is not { IsPublic: true }))
                        problems.Add($"{Path.GetFileName(file)}: {element.Groups[1].Value}.{attr} -> {path} is read-only; add Mode=OneWay");
                }
            }
        }

        Assert.True(checkedCount > 10, $"expected to find bindings, found {checkedCount}");
        Assert.True(problems.Count == 0, string.Join("\n        ", problems));
    }

    private static string FindAppDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "src", "ForgeLauncher.App")))
            dir = dir.Parent;
        return dir is null
            ? throw new DirectoryNotFoundException("Couldn't find src/ForgeLauncher.App from the test folder")
            : Path.Combine(dir.FullName, "src", "ForgeLauncher.App");
    }
}
