using ChromeUrlRouter.Core.Configuration;
using ChromeUrlRouter.Core.Profiles;
using ChromeUrlRouter.Core.Routing;
using ChromeUrlRouter.Windows.Localization;
using ChromeUrlRouter.Windows.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace ChromeUrlRouter.Desktop;

/// <summary>Routing rules page: test a link, default for unknown links, add, search, filter, inline edits.</summary>
internal sealed partial class SettingsWindow
{
    private string testText = string.Empty;
    private string addText = string.Empty;
    private bool addExact = true;
    private string addTarget = ProfileIds.Ask;
    private string query = string.Empty;
    private string filterProfile = RuleFilter.AllProfiles;

    private List<(string Id, string Label)> Targets(RouterConfiguration config) =>
        [(ProfileIds.Ask, T(UiKey.AskOption)), .. config.Profiles.Select(p => (p.Id, p.Name + (p.Archived ? T(UiKey.ArchivedSuffix) : string.Empty)))];

    private static ComboBox TargetBox(List<(string Id, string Label)> targets, string selectedId, double width)
    {
        var box = new ComboBox { MinWidth = width };
        foreach (var (_, label) in targets)
        {
            box.Items.Add(label);
        }

        box.SelectedIndex = Math.Max(0, targets.FindIndex(t => t.Id == selectedId));
        return box;
    }

    private void BuildRulesPage(StackPanel body, RouterConfiguration config)
    {
        body.Children.Add(Ui.PageHeader(T(UiKey.NavRules), T(UiKey.RulesSub)));
        body.Children.Add(BuildTestCard(config));

        var targets = Targets(config);
        var defaultBox = TargetBox(targets, config.DefaultTarget, 220);
        AutomationProperties.SetName(defaultBox, T(UiKey.DefaultLabel));
        defaultBox.SelectionChanged += (_, _) =>
        {
            string id = targets[Math.Max(0, defaultBox.SelectedIndex)].Id;
            if (id != config.DefaultTarget)
            {
                SaveConfig(config with { DefaultTarget = id }, UiKey.ToastSavedDefault, string.Empty);
            }
        };
        body.Children.Add(Ui.SettingRow(T(UiKey.DefaultLabel), T(UiKey.DefaultSub), defaultBox));

        body.Children.Add(BuildAddRow(config, targets));

        var list = new StackPanel();
        void RenderList()
        {
            list.Children.Clear();
            RenderRuleList(list, config, targets);
        }

        body.Children.Add(BuildFilterRow(config, RenderList));
        RenderList();
        body.Children.Add(Ui.Card(list, new Thickness(0)));
    }

    private Border BuildTestCard(RouterConfiguration config)
    {
        var box = new TextBox { PlaceholderText = T(UiKey.TestPlaceholder), Text = testText };
        AutomationProperties.SetName(box, T(UiKey.TestLabel));
        var initial = new TextBlock { FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.White), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var swatch = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(6), Child = initial };
        var title = Ui.Text(string.Empty, 14, bold: true);
        var detail = Ui.Text(string.Empty, 12, secondary: true, wrap: true);

        void Update()
        {
            var e = RouteExplainer.Explain(config, box.Text);
            string why = e.MatchedRule is null
                ? T(UiKey.TestNoRule)
                : T(UiKey.TestMatched, ("domain", e.MatchedRule.Domain), ("scope", T(e.MatchedRule.Scope == MatchScope.Exact ? UiKey.ScopeExactLong : UiKey.ScopeSubLong)));
            if (e.ViaSafeLinks)
            {
                why += " · " + T(UiKey.ViaSafeLinks);
            }

            // The colour square first; a profile with an imported icon shows it (loaded off the UI thread).
            ProfileIcons.Cancel(swatch);
            swatch.Child = initial;
            (swatch.Background, initial.Text, title.Text, detail.Text) = e.Kind switch
            {
                RouteExplanationKind.Empty => (Ui.Res("ControlStrokeColorDefaultBrush"), string.Empty, T(UiKey.TestEmptyTitle), T(UiKey.TestEmptyDetail)),
                RouteExplanationKind.Invalid => (Ui.Res("SystemFillColorCriticalBrush"), "!", T(UiKey.TestInvalidTitle), T(UiKey.TestInvalidDetail)),
                RouteExplanationKind.SafeLinks => (Ui.Res("AccentFillColorDefaultBrush"), "?", T(UiKey.TestSafeTitle), T(UiKey.TestSafeDetail)),
                RouteExplanationKind.Profile => (Ui.ColorBrush(e.Profile!.Color), Ui.InitialOf(e.Profile.Name), T(UiKey.TestOpensIn, ("name", e.Profile.Name)), why),
                _ => (Ui.Res("AccentFillColorDefaultBrush"), "?", T(UiKey.TestAskTitle), e.Profile is { Archived: true } ? why + " · " + T(UiKey.TestArchived, ("name", e.Profile.Name)) : why),
            };
            if (e.Kind == RouteExplanationKind.Profile)
            {
                ProfileIcons.Attach(swatch, IconSource, e.Profile!.Id, 28);
            }
        }

        box.TextChanged += (_, _) =>
        {
            testText = box.Text;
            Update();
        };
        Update();

        var result = new Grid { ColumnSpacing = 12 };
        result.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        result.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        result.Children.Add(swatch);
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(title);
        texts.Children.Add(detail);
        Grid.SetColumn(texts, 1);
        result.Children.Add(texts);

        var stack = new StackPanel { Spacing = 10 };
        stack.Children.Add(Ui.Text(T(UiKey.TestLabel), 14, bold: true));
        stack.Children.Add(box);
        stack.Children.Add(result);
        return Ui.Card(stack);
    }

    private StackPanel BuildAddRow(RouterConfiguration config, List<(string Id, string Label)> targets)
    {
        var input = new TextBox { PlaceholderText = T(UiKey.AddPlaceholder), Text = addText };
        AutomationProperties.SetName(input, T(UiKey.AddPlaceholder));
        var scope = new ComboBox { Items = { T(UiKey.ScopeExactLong), T(UiKey.ScopeSubLong) }, SelectedIndex = addExact ? 0 : 1, MinWidth = 170 };
        AutomationProperties.SetName(scope, T(UiKey.MatchLabel));
        var target = TargetBox(targets, addTarget, 190);
        AutomationProperties.SetName(target, T(UiKey.ProfileForNewRule));
        var add = Ui.AccentButton(T(UiKey.AddButton));
        var hint = Ui.Text(string.Empty, 12, secondary: true, wrap: true);
        string? host = null;

        void Update()
        {
            string text = input.Text.Trim();
            host = null;
            if (text.Length == 0)
            {
                hint.Text = T(UiKey.AddHintEmpty);
                hint.Foreground = Ui.Res("TextFillColorSecondaryBrush");
            }
            else if (!HostInput.TryNormalize(text, out var normalized))
            {
                hint.Text = T(UiKey.AddHintInvalid);
                hint.Foreground = Ui.Res("SystemFillColorCriticalBrush");
            }
            else if (config.Rules.Any(r => HostNormalizer.Normalize(r.Domain) == normalized))
            {
                hint.Text = T(UiKey.AddHintDuplicate, ("domain", normalized));
                hint.Foreground = Ui.Res("SystemFillColorCriticalBrush");
            }
            else
            {
                host = normalized;
                hint.Text = T(UiKey.AddHintOk, ("domain", normalized));
                hint.Foreground = Ui.Res("TextFillColorSecondaryBrush");
            }

            add.IsEnabled = host is not null;
        }

        input.TextChanged += (_, _) =>
        {
            addText = input.Text;
            Update();
        };
        scope.SelectionChanged += (_, _) => addExact = scope.SelectedIndex == 0;
        target.SelectionChanged += (_, _) => addTarget = targets[Math.Max(0, target.SelectedIndex)].Id;
        add.Click += (_, _) =>
        {
            if (host is null)
            {
                return;
            }

            var rule = new RoutingRule(host, addTarget, addExact ? MatchScope.Exact : MatchScope.Subdomains);
            addText = string.Empty;
            SaveConfig(config with { Rules = [rule, .. config.Rules] }, UiKey.ToastAdded, host);
        };
        Update();

        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(input);
        Grid.SetColumn(scope, 1);
        row.Children.Add(scope);
        Grid.SetColumn(target, 2);
        row.Children.Add(target);
        Grid.SetColumn(add, 3);
        row.Children.Add(add);

        var stack = new StackPanel { Spacing = 6 };
        stack.Children.Add(row);
        stack.Children.Add(hint);
        return stack;
    }

    private Grid BuildFilterRow(RouterConfiguration config, Action renderList)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // Many profiles: the chips continue on the next line; the search box stays at the top left.
        var row = new WrapPanel { VerticalAlignment = VerticalAlignment.Top };
        var search = new TextBox { PlaceholderText = T(UiKey.SearchPlaceholder), Text = query, Width = 280, VerticalAlignment = VerticalAlignment.Top };
        AutomationProperties.SetName(search, T(UiKey.SearchPlaceholder));
        search.TextChanged += (_, _) =>
        {
            query = search.Text;
            renderList();
        };
        grid.Children.Add(search);

        foreach (var (id, label) in new[] { (RuleFilter.AllProfiles, T(UiKey.ChipAll)) }.Concat(config.Profiles.Select(p => (p.Id, p.Name))))
        {
            var chip = new ToggleButton { Content = label, IsChecked = filterProfile == id, CornerRadius = new CornerRadius(16) };
            chip.Click += (_, _) =>
            {
                filterProfile = id;
                RenderPage();
            };
            row.Children.Add(chip);
        }

        Grid.SetColumn(row, 1);
        grid.Children.Add(row);
        return grid;
    }

    private void RenderRuleList(StackPanel list, RouterConfiguration config, List<(string Id, string Label)> targets)
    {
        var rules = RuleFilter.Apply(config, query, filterProfile, T(UiKey.AskOption));
        var header = Ui.Text(T(UiKey.RuleListCount, ("shown", rules.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("total", config.Rules.Count.ToString(System.Globalization.CultureInfo.InvariantCulture))), 12, secondary: true);
        header.Margin = new Thickness(16, 10, 16, 6);
        header.HorizontalAlignment = HorizontalAlignment.Right;
        list.Children.Add(header);

        if (rules.Count == 0)
        {
            var empty = Ui.Text(T(UiKey.NoRulesMatch), 14, secondary: true);
            empty.Margin = new Thickness(16, 16, 16, 24);
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            list.Children.Add(empty);
            return;
        }

        foreach (var rule in rules)
        {
            list.Children.Add(RuleRow(config, targets, rule));
        }
    }

    private Grid RuleRow(RouterConfiguration config, List<(string Id, string Label)> targets, RoutingRule rule)
    {
        string domainKey = HostNormalizer.Normalize(rule.Domain);
        RouterConfiguration With(Func<RoutingRule, RoutingRule> change) =>
            config with { Rules = config.Rules.Select(r => HostNormalizer.Normalize(r.Domain) == domainKey ? change(r) : r).ToArray() };

        var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(16, 6, 8, 6), BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = Ui.Res("CardStrokeColorDefaultBrush") };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var domain = Ui.Text(rule.Domain, 14, bold: true);
        domain.VerticalAlignment = VerticalAlignment.Center;
        domain.IsTextSelectionEnabled = true;
        row.Children.Add(domain);

        string scopeLong = T(rule.Scope == MatchScope.Exact ? UiKey.ScopeExactLong : UiKey.ScopeSubLong);
        var scope = new Button { Content = T(rule.Scope == MatchScope.Exact ? UiKey.ScopeExactShort : UiKey.ScopeSubShort), CornerRadius = new CornerRadius(14), FontSize = 12, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(scope, T(UiKey.ScopeToggle, ("domain", rule.Domain), ("scope", scopeLong)));
        scope.Click += (_, _) => SaveConfig(With(r => r with { Scope = r.Scope == MatchScope.Exact ? MatchScope.Subdomains : MatchScope.Exact }), UiKey.ToastSaved, rule.Domain);
        Grid.SetColumn(scope, 1);
        row.Children.Add(scope);

        var target = TargetBox(targets, config.FindProfile(rule.Target) is null ? ProfileIds.Ask : rule.Target, 200);
        AutomationProperties.SetName(target, T(UiKey.ProfileFor, ("domain", rule.Domain)));
        target.SelectionChanged += (_, _) =>
        {
            string id = targets[Math.Max(0, target.SelectedIndex)].Id;
            if (id != rule.Target)
            {
                SaveConfig(With(r => r with { Target = id }), UiKey.ToastSaved, rule.Domain);
            }
        };
        Grid.SetColumn(target, 2);
        row.Children.Add(target);

        var delete = Ui.IconButton("", T(UiKey.DeleteRule, ("domain", rule.Domain)), (_, _) =>
            SaveConfig(config with { Rules = config.Rules.Where(r => HostNormalizer.Normalize(r.Domain) != domainKey).ToArray() }, UiKey.ToastDeleted, rule.Domain));
        Grid.SetColumn(delete, 3);
        row.Children.Add(delete);
        return row;
    }
}
