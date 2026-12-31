using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The properties of the selected block, laid out like the Properties window of Visual Studio (dark theme): an object selector, a toolbar
/// (categorized or alphabetical, search), a two-column grid with a draggable splitter and collapsible categories, and a description pane.
/// The editors come from the block's template (kind, unit, range, step, choices): a text box and a small slider for a number with a range,
/// a list for a choice, a text box for the rest (several lines for a multiline text; a "…" button opens a long value in a large editor window). A change is written to the song as the block's
/// parameter line (Edits.SetParameter), the same as the web Studio does; the board and the source follow the text.
/// </summary>
public sealed partial class PropertiesPanel : UserControl
{
    private const double RowHeight = 22;
    private const double GutterWidth = 14;

    private const string ComboXaml = """
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
            xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="ComboBox">
          <Grid SnapsToDevicePixels="True">
            <ToggleButton Focusable="False" ClickMode="Press"
                IsChecked="{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}">
              <ToggleButton.Template>
                <ControlTemplate TargetType="ToggleButton">
                  <Border x:Name="Bd" Background="#252526" BorderBrush="Transparent" BorderThickness="1">
                    <TextBlock Text="&#xE70D;" FontFamily="Segoe MDL2 Assets" FontSize="8" Foreground="#9D9D9D"
                        HorizontalAlignment="Right" VerticalAlignment="Center" Margin="0,0,5,0" />
                  </Border>
                  <ControlTemplate.Triggers>
                    <Trigger Property="IsMouseOver" Value="True">
                      <Setter TargetName="Bd" Property="BorderBrush" Value="#007ACC" />
                    </Trigger>
                    <Trigger Property="IsChecked" Value="True">
                      <Setter TargetName="Bd" Property="BorderBrush" Value="#007ACC" />
                      <Setter TargetName="Bd" Property="Background" Value="#333337" />
                    </Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate>
              </ToggleButton.Template>
            </ToggleButton>
            <ContentPresenter IsHitTestVisible="False" Margin="3,0,18,0" HorizontalAlignment="Left" VerticalAlignment="Center"
                Content="{TemplateBinding SelectionBoxItem}" ContentTemplate="{TemplateBinding SelectionBoxItemTemplate}"
                ContentStringFormat="{TemplateBinding SelectionBoxItemStringFormat}" />
            <Popup x:Name="PART_Popup" Placement="Bottom" AllowsTransparency="True" Focusable="False" PopupAnimation="None"
                IsOpen="{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}">
              <Border Background="#1B1B1C" BorderBrush="#3F3F46" BorderThickness="1" MaxHeight="{TemplateBinding MaxDropDownHeight}"
                  MinWidth="{Binding ActualWidth, RelativeSource={RelativeSource TemplatedParent}}">
                <ScrollViewer>
                  <ItemsPresenter KeyboardNavigation.DirectionalNavigation="Contained" />
                </ScrollViewer>
              </Border>
            </Popup>
          </Grid>
        </ControlTemplate>
        """;

    private const string SliderXaml = """
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
            xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="Slider">
          <Grid Background="Transparent" SnapsToDevicePixels="True">
            <Border x:Name="Line" Height="2" VerticalAlignment="Center" Background="#3F3F46" />
            <Track x:Name="PART_Track">
              <Track.DecreaseRepeatButton>
                <RepeatButton Command="{x:Static Slider.DecreaseLarge}" Focusable="False">
                  <RepeatButton.Template>
                    <ControlTemplate TargetType="RepeatButton">
                      <Grid Background="Transparent">
                        <Border Height="2" VerticalAlignment="Center" Background="#007ACC" />
                      </Grid>
                    </ControlTemplate>
                  </RepeatButton.Template>
                </RepeatButton>
              </Track.DecreaseRepeatButton>
              <Track.IncreaseRepeatButton>
                <RepeatButton Command="{x:Static Slider.IncreaseLarge}" Focusable="False">
                  <RepeatButton.Template>
                    <ControlTemplate TargetType="RepeatButton">
                      <Grid Background="Transparent" />
                    </ControlTemplate>
                  </RepeatButton.Template>
                </RepeatButton>
              </Track.IncreaseRepeatButton>
              <Track.Thumb>
                <Thumb Focusable="False">
                  <Thumb.Template>
                    <ControlTemplate TargetType="Thumb">
                      <Border x:Name="Knob" Width="6" Height="12" Background="#9D9D9D" />
                      <ControlTemplate.Triggers>
                        <Trigger Property="IsMouseOver" Value="True">
                          <Setter TargetName="Knob" Property="Background" Value="#F1F1F1" />
                        </Trigger>
                        <Trigger Property="IsDragging" Value="True">
                          <Setter TargetName="Knob" Property="Background" Value="#007ACC" />
                        </Trigger>
                      </ControlTemplate.Triggers>
                    </ControlTemplate>
                  </Thumb.Template>
                </Thumb>
              </Track.Thumb>
            </Track>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property="IsKeyboardFocused" Value="True">
              <Setter TargetName="Line" Property="Background" Value="#007ACC" />
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
        """;

    // the large text box of the "…" editor window: a visible scroll bar when the text is longer than the box (the app's TextBox style hides it)
    private const string LongBoxXaml = """
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
            xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="TextBox">
          <Border x:Name="Box" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}"
              BorderThickness="{TemplateBinding BorderThickness}" SnapsToDevicePixels="True">
            <ScrollViewer x:Name="PART_ContentHost" Focusable="False" HorizontalScrollBarVisibility="Disabled" VerticalScrollBarVisibility="Auto" />
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsKeyboardFocused" Value="True">
              <Setter TargetName="Box" Property="BorderBrush" Value="#007ACC" />
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
        """;

    private static readonly SolidColorBrush Back = Frozen(0x25, 0x25, 0x26);
    private static readonly SolidColorBrush EditorBack = Frozen(0x1E, 0x1E, 0x1E);
    private static readonly SolidColorBrush ChromeBack = Frozen(0x2D, 0x2D, 0x30);
    private static readonly SolidColorBrush GridLine = Frozen(0x3F, 0x3F, 0x46);
    private static readonly Brush CategoryPlate = StudioMaterials.PanelHead();
    private static readonly SolidColorBrush CategoryBack = Frozen(0x2D, 0x2D, 0x30);
    private static readonly SolidColorBrush TextBrush = Frozen(0xF1, 0xF1, 0xF1);
    private static readonly SolidColorBrush Muted = Frozen(0x9D, 0x9D, 0x9D);
    private static readonly SolidColorBrush SelectionBack = Frozen(0x09, 0x47, 0x71);
    private static readonly SolidColorBrush Accent = Frozen(0x00, 0x7A, 0xCC);
    private static readonly SolidColorBrush FieldBack = Frozen(0x33, 0x33, 0x37);
    private static readonly SolidColorBrush ButtonBack = Frozen(0x3E, 0x3E, 0x40);
    private static readonly SolidColorBrush MissingBrush = Frozen(0xF4, 0x87, 0x71);
    private static readonly FontFamily Glyphs = new("Segoe MDL2 Assets");
    private static readonly string[] CategoryOrder = ["Sound", "Choices", "Text", "Files", "Other"];
    // a WPF template belongs to the thread that made it: one per thread (the Studio has one UI thread; the picture tests have several)
    private static readonly ThreadLocal<ControlTemplate?> comboTemplate = new(() => ParseTemplate(ComboXaml));
    private static ControlTemplate? ComboTemplate => comboTemplate.Value;
    private static readonly ThreadLocal<ControlTemplate?> sliderTemplate = new(() => ParseTemplate(SliderXaml));
    internal static ControlTemplate? SliderTemplate => sliderTemplate.Value;
    private static readonly ThreadLocal<ControlTemplate?> longboxTemplate = new(() => ParseTemplate(LongBoxXaml));
    private static ControlTemplate? LongBoxTemplate => longboxTemplate.Value;

    private readonly Style itemStyle = ItemStyle();
    private readonly TextBlock objectText;
    private readonly HearSwitch hear = new(words: false);   // the chosen block live on its own, so a knob is heard while it turns
    private readonly Button editorButton = new() { Margin = new Thickness(2), Padding = new Thickness(8, 0, 8, 0), Visibility = Visibility.Collapsed };
    private readonly Border nameHead;
    private readonly Border categorizedButton;
    private readonly Border alphabeticalButton;
    private readonly FindField search;
    private readonly TextBlock searchHint;
    private readonly ScrollViewer scroller;
    private readonly TextBlock descriptionTitle;
    private readonly TextBlock descriptionText;
    private readonly RowDefinition descriptionRow = new() { Height = new GridLength(80), MinHeight = 24 };
    private StackPanel? descriptionPanel;
    private bool descriptionSized;   // the person dragged the splitter: the pane keeps that height
    private readonly HashSet<string> collapsed = new(StringComparer.Ordinal);
    private readonly HashSet<string> absentSeen = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RowParts> rowParts = new(StringComparer.Ordinal);
    private Dictionary<string, string> written = new(StringComparer.Ordinal);
    private TemplateSpec? template;
    private SpecData? specData;
    private ComponentDefinition? component;
    private IReadOnlyList<ComponentUiNode> layout = [];
    private string? block;
    private SongDocument? owner;
    private string blockType = string.Empty;
    private string? selected;
    private bool alphabetical;
    private double nameWidth = 130;

    public PropertiesPanel()
    {
        Background = Back;
        Foreground = TextBrush;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 12;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;

        Grid root = new() { Background = Back };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 44 });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(5) });
        root.RowDefinitions.Add(descriptionRow);

        // The object selector: the chosen block as "name  type", read-only.
        objectText = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 4, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        TextBlock chevron = new()
        {
            Text = "",
            FontFamily = Glyphs,
            FontSize = 8,
            Foreground = Muted,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 6, 0),
        };
        DockPanel.SetDock(chevron, Dock.Right);
        DockPanel.SetDock(editorButton, Dock.Right);   // the editor of a synth, sampler or drum voice: always in view, whatever the rows below
        DockPanel headerLine = new();
        headerLine.Children.Add(chevron);
        headerLine.Children.Add(editorButton);
        hear.Button.Margin = editorButton.Margin;
        hear.Button.Padding = editorButton.Padding;
        DockPanel.SetDock(hear.Button, Dock.Right);
        headerLine.Children.Add(hear.Button);
        editorButton.Click += (_, _) =>
        {
            if (editorButton.Tag is ValueTuple<SongDocument, string, Action<SongDocument, string>> open) open.Item3(open.Item1, open.Item2);
        };
        headerLine.Children.Add(objectText);
        Border header = new()
        {
            Margin = new Thickness(4, 4, 4, 2),
            Height = RowHeight,
            Background = StudioMaterials.On ? StudioMaterials.PanelHead() : FieldBack,
            BorderBrush = GridLine,
            BorderThickness = new Thickness(1),
            Child = headerLine,
        };
        nameHead = header;
        Grid.SetRow(header, 0);
        root.Children.Add(header);

        // The toolbar: Categorized, Alphabetical and the search box.
        categorizedButton = ToolButton("", "Categorized");
        alphabeticalButton = ToolButton("", "Alphabetical");
        categorizedButton.MouseLeftButtonUp += (_, _) => SetAlphabetical(false);
        alphabeticalButton.MouseLeftButtonUp += (_, _) => SetAlphabetical(true);
        DockPanel.SetDock(categorizedButton, Dock.Left);
        DockPanel.SetDock(alphabeticalButton, Dock.Left);
        search = new FindField
        {
            Height = RowHeight,
            Background = FieldBack,
            Foreground = TextBrush,
            CaretBrush = TextBrush,
            SelectionBrush = Accent,
            BorderBrush = GridLine,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(2, 0, 18, 0),
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        System.Windows.Automation.AutomationProperties.SetName(search, "Search Properties");
        searchHint = new TextBlock
        {
            Text = "Search Properties (Ctrl+E)",
            Foreground = Muted,
            IsHitTestVisible = false,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(5, 0, 0, 0),
        };
        TextBlock searchGlyph = new()
        {
            Text = "",
            FontFamily = Glyphs,
            FontSize = 11,
            Foreground = Muted,
            IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 5, 0),
        };
        search.TextChanged += (_, _) =>
        {
            searchHint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Render();
        };
        search.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && search.Text.Length > 0) { search.Text = string.Empty; e.Handled = true; }
        };
        Grid searchBox = new() { Margin = new Thickness(6, 0, 0, 0) };
        searchBox.Children.Add(search);
        searchBox.Children.Add(searchHint);
        searchBox.Children.Add(searchGlyph);
        DockPanel toolbar = new() { Margin = new Thickness(4, 2, 4, 4) };
        toolbar.Children.Add(categorizedButton);
        toolbar.Children.Add(alphabeticalButton);
        toolbar.Children.Add(searchBox);
        Grid.SetRow(toolbar, 1);
        root.Children.Add(toolbar);

        // The grid of properties.
        scroller = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Background = Back,
            Focusable = false,
        };
        Border gridFrame = new() { BorderBrush = GridLine, BorderThickness = new Thickness(0, 1, 0, 1), Child = scroller };
        Grid.SetRow(gridFrame, 2);
        root.Children.Add(gridFrame);
        if (StudioMaterials.On) scroller.ScrollChanged += (_, _) => ShowWholeRows(gridFrame);

        // The splitter above the description pane.
        GridSplitter descriptionSplitter = new()
        {
            Height = 5,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            ResizeDirection = GridResizeDirection.Rows,
            ResizeBehavior = GridResizeBehavior.PreviousAndNext,
            Background = CategoryBack,
            ShowsPreview = false,
        };
        descriptionSplitter.DragCompleted += (_, _) => descriptionSized = true;
        Grid.SetRow(descriptionSplitter, 3);
        root.Children.Add(descriptionSplitter);

        // The description pane: the chosen property's label in bold and its documentation.
        descriptionTitle = new TextBlock { Foreground = TextBrush, TextWrapping = TextWrapping.Wrap };
        descriptionText = new TextBlock { Foreground = TextBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) };
        StackPanel description = new() { Margin = new Thickness(6, 4, 6, 4) };
        descriptionPanel = description;
        description.Children.Add(descriptionTitle);
        description.Children.Add(descriptionText);
        ScrollViewer descriptionScroll = new()
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
            Content = description,
        };
        Border descriptionFrame = new() { Background = Back, BorderBrush = GridLine, BorderThickness = new Thickness(0, 1, 0, 0), Child = descriptionScroll };
        descriptionFrame.SizeChanged += (_, e) => { if (e.WidthChanged) FitDescription(); };
        Grid.SetRow(descriptionFrame, 4);
        root.Children.Add(descriptionFrame);

        Content = root;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.E && Keyboard.Modifiers == ModifierKeys.Control) { search.Focus(); search.SelectAll(); e.Handled = true; }
        };
        UpdateToolButtons();
        Clear("Choose a block on the board.");
    }

    /// <summary>A parameter was changed: block, parameter, the value as it goes into the song.</summary>
    internal event Action<OwnedPropertyEdit<SongDocument>>? ParameterChanged;

    /// <summary>Shows the parameters of a block, or a hint when there is none.</summary>
    public void Show(BlockNode? node, SpecData spec, SongDocument? document)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (Defer(node, spec, document)) return;
        waiting = null;
        specData = spec;
        stamp = new PanelStamp(document?.Revision ?? 0);   // the editors of an older panel keep their own
        kept = null;
        if (node is null)
        {
            Clear("Choose a block on the board.");
            ShowSong(document);
            return;
        }

        if (ComponentTemplates.For(document?.Parsed, node, spec) is not { } found) { Clear($"{node.Name}: the type {node.Type} has no template here."); return; }
        bool same = block == node.Name && ReferenceEquals(owner, document);
        double scroll = scroller.VerticalOffset;
        string? focused = same ? FocusedParameter() : null;
        if (!same) selected = null;
        block = node.Name;
        owner = document;
        blockType = node.Type;
        template = found;
        component = ComponentLayout.DefinitionOf(document?.Parsed, node, found);
        layout = component is null ? [] : ComponentUiReader.Effective(component).Panel;
        if (!ComponentLayout.UsesLayout(layout)) layout = [];
        written = node.Parameters.GroupBy(p => p.Name).ToDictionary(g => g.Key, g => g.Last().Value, StringComparer.Ordinal);
        ShowHead(node, document);
        ShowEditorButton(document, node.Name, found.Id);
        hear.Show(document, node.Name);
        Render();
        kept = KeepKey.Of(this, node, found, document);
        Builds++;
        AdoptHeld();
        if (same)
        {
            // The panel is rebuilt after every change: keep the place in the list and the editor that had the keyboard.
            scroller.ScrollToVerticalOffset(scroll);
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => scroller.ScrollToVerticalOffset(scroll)));
        }

        if (focused is not null && rowParts.TryGetValue(focused, out RowParts? parts) && parts.Focus is Control target)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                if (!target.IsVisible) return;
                target.Focus();
                if (target is TextBox box) box.CaretIndex = box.Text.Length;
            }));
        }
    }

    // the name and the type of the block; in AMPLE Metal the head takes the colour of its group
    private void ShowHead(BlockNode node, SongDocument? document)
    {
        Color? colour = document?.GroupColours.OfBlock(node.Name);
        ShowGroupColour(colour);
        Brush quiet = StudioMaterials.On ? StudioMaterials.DimInkBrush : Muted;
        objectText.Inlines.Clear();
        if (StudioMaterials.On)
        {
            string? group = document is null ? null : BlockGroups.Of(document.Groups, node.Name)?.Shown;
            objectText.Inlines.Add(new System.Windows.Documents.Run(node.Name) { Foreground = StudioMaterials.LightInkBrush, FontWeight = FontWeights.SemiBold });
            objectText.Inlines.Add(new System.Windows.Documents.LineBreak());
            objectText.Inlines.Add(new System.Windows.Documents.Run(group is null ? node.Type : $"{node.Type}, {group}") { Foreground = StudioMaterials.DimInkBrush });
            return;
        }

        objectText.Inlines.Add(new System.Windows.Documents.Run(node.Name) { Foreground = colour is null ? TextBrush : StudioMaterials.DarkInkBrush });
        objectText.Inlines.Add(new System.Windows.Documents.Run("  " + node.Type) { Foreground = colour is null ? quiet : StudioMaterials.DarkInkBrush });
    }

    private void ShowGroupColour(Color? colour)
    {
        if (!StudioMaterials.On) return;
        // the name on a dark ground, with the colour of the group along its edge
        nameHead.Height = 46;
        nameHead.Background = StudioMaterials.GroupBack;
        nameHead.BorderThickness = new Thickness(5, 0, 0, 0);
        nameHead.BorderBrush = StudioMaterials.Solid(colour ?? StudioMaterials.Pink);
        knobColour = colour ?? StudioMaterials.Pink;
    }

    /// <summary>
    /// With no block selected the panel tells about the song itself: its project line and what it holds. The tempo and the meter can be typed there (plan F3): Enter or
    /// leaving the field writes them into the composition line as one change that Undo takes back; Escape reverts.
    /// </summary>
    private void ShowSong(SongDocument? document)
    {
        AmpleDocument? song = document?.Parsed;
        IReadOnlyList<(string Label, string Value)> rows = SongSummary.Rows(song, document?.Diagnostics ?? []);   // counted as the Error List counts (Z16)
        if (rows.Count == 0) return;
        ShowGroupColour(null);
        objectText.Inlines.Clear();
        objectText.Inlines.Add(new System.Windows.Documents.Run("Song") { Foreground = TextBrush });
        StackPanel list = new() { Margin = new Thickness(6) };
        foreach ((string label, string value) in rows)
        {
            DockPanel row = new() { Margin = new Thickness(0, 2, 0, 2), LastChildFill = true };
            TextBlock name = new() { Text = label, Foreground = Muted, Width = 110, TextTrimming = TextTrimming.CharacterEllipsis };
            DockPanel.SetDock(name, Dock.Left);
            row.Children.Add(name);
            if (document is not null && song?.Project is not null && label is "Tempo" or "Meter")
            {
                row.Children.Add(SongField(document, label, label == "Tempo" ? value.Replace(" BPM", string.Empty, StringComparison.Ordinal) : value));
            }
            else
            {
                row.Children.Add(new TextBlock { Text = value, Foreground = TextBrush, TextWrapping = TextWrapping.Wrap });
            }

            list.Children.Add(row);
        }

        list.Children.Add(new TextBlock { Text = "No block selected", Foreground = Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) });
        scroller.Content = list;
        System.Windows.Automation.AutomationProperties.SetName(list, "Song properties");
    }

    // the tempo or meter field of the song properties
    private static FrameworkElement SongField(SongDocument document, string label, string value)
    {
        TextBox box = ValueBox(value, FontWeights.Normal);
        box.BorderThickness = new Thickness(1);
        box.BorderBrush = GridLine;
        box.ToolTip = label == "Tempo" ? "Beats per minute; Enter writes it into the composition line" : "Beats per bar, as 3/4 or 6/8; Enter writes it into the composition line";
        System.Windows.Automation.AutomationProperties.SetName(box, "Song " + label.ToLowerInvariant());
        bool sent = false;
        void Commit()
        {
            string typed = box.Text.Trim();
            if (typed.Length == 0) box.Text = value;
            if (sent || typed.Length == 0 || typed == value) return;
            sent = true;
            box.Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
            {
                if (label == "Tempo") document.SetSongTempo(typed);
                else document.SetSongMeter(typed);
            }));
        }

        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Commit(); e.Handled = true; }
            else if (e.Key == Key.Escape) { box.Text = value; box.SelectAll(); e.Handled = true; }
        };
        box.LostKeyboardFocus += (_, _) => Commit();
        if (label != "Tempo") return box;
        DockPanel line = new() { LastChildFill = true };
        TextBlock unit = new() { Text = "BPM", Foreground = Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
        DockPanel.SetDock(unit, Dock.Right);
        line.Children.Add(unit);
        line.Children.Add(box);
        return line;
    }

    private void Clear(string hint)
    {
        editorButton.Visibility = Visibility.Collapsed;
        hear.Show(null, string.Empty);
        block = null;
        owner = null;
        template = null;
        kept = null;
        selected = null;
        rowParts.Clear();
        ShowGroupColour(null);
        objectText.Inlines.Clear();
        objectText.Inlines.Add(new System.Windows.Documents.Run("(no selection)") { Foreground = Muted });
        scroller.Content = new TextBlock { Text = hint, Foreground = Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6) };
        descriptionTitle.Inlines.Clear();
        descriptionText.Text = string.Empty;
    }

    private void SetAlphabetical(bool value)
    {
        if (alphabetical == value) return;
        alphabetical = value;
        UpdateToolButtons();
        Render();
    }

    private void UpdateToolButtons()
    {
        foreach ((Border button, bool on) in new[] { (categorizedButton, !alphabetical), (alphabeticalButton, alphabetical) })
        {
            button.Background = on ? ButtonBack : Brushes.Transparent;
            button.BorderBrush = on ? Accent : Brushes.Transparent;
        }
    }

    private Border ToolButton(string glyph, string tip)
    {
        Border button = new()
        {
            Width = RowHeight,
            Height = RowHeight,
            Margin = new Thickness(0, 0, 2, 0),
            BorderThickness = new Thickness(1),
            Background = Brushes.Transparent,
            BorderBrush = Brushes.Transparent,
            Cursor = Cursors.Hand,
            ToolTip = tip,
            Child = new TextBlock
            {
                Text = glyph,
                FontFamily = Glyphs,
                FontSize = 12,
                Foreground = TextBrush,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        button.MouseEnter += (_, _) => { if (!ReferenceEquals(button.BorderBrush, Accent)) button.Background = ButtonBack; };
        button.MouseLeave += (_, _) => UpdateToolButtons();
        return button;
    }

    /// <summary>Builds the grid from the current block, the sort order, the search text and the collapsed categories.</summary>
    private void Render()
    {
        rowParts.Clear();
        turns.Clear();
        ForgetTwins();
        if (template is null || block is null) return;
        string filter = search.Text.Trim();
        sectionSearch = filter;
        ISet<string> laidOut = filter.Length == 0 ? ComponentLayout.PropertiesIn(layout) : new HashSet<string>();   // shown by the layout, not in the rows
        if (filter.Length == 0) PluginLaidOut(ref laidOut);
        HashSet<int> sectionBands = PeqSectionBands();   // a band of a peq 2.0 with a section is edited in its section rows (they show the flat value greyed)
        BlockNode? parsedBlock = owner?.Parsed?.Blocks.FirstOrDefault(b => b.Name == block);
        bool sectioned = parsedBlock is { Sections.Count: > 0 };
        List<TemplateParameterSpec> shown = [.. template.ParameterSpecs.Values
            .Where(p => !laidOut.Contains(p.Name))
            .Where(p => !MixChannels.Has(blockType) || MixChannels.Of(p.Name) is null || written.ContainsKey(p.Name))   // of the 32 values of single inputs those the song has
            .Where(p => !PeqFlatOfSectionBand(p.Name, sectionBands))
            .Where(p => !sectioned || written.ContainsKey(p.Name) || !SectionRows.IsFlatReplaced(parsedBlock, blockType, p.Name))
            .Where(p => filter.Length == 0
            || p.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
            || DisplayName(p).Contains(filter, StringComparison.OrdinalIgnoreCase))];

        Grid table = new() { Background = Back };
        ColumnDefinition nameColumn = new() { Width = new GridLength(nameWidth), MinWidth = 40 };
        table.ColumnDefinitions.Add(nameColumn);
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 40 });
        int row = 0;
        if (owner is not null && filter.Length == 0) AddPluginStatusRow(table, ref row);
        bool valuesFirst = StudioMaterials.On && filter.Length == 0 && owner is not null;   // under the knobs come the values; the name, the colour and the automation follow them
        if (!valuesFirst) AddFacts();
        void AddFacts()
        {
            AddNameRow(table, row++);   // (Name) first, as in Visual Studio: a rename here is a refactor of every use
            if (filter.Length == 0 || "tint".Contains(filter, StringComparison.OrdinalIgnoreCase)) AddTintRow(table, row++);
            if (KeyEdits.Has(template) && owner?.Parsed is not null && (filter.Length == 0 || "sidechain".Contains(filter, StringComparison.OrdinalIgnoreCase)))
            {
                AddSidechainRow(table, row++);
            }

            if (HasTrack(template) && owner?.Parsed is not null && (filter.Length == 0 || "mixer track".Contains(filter, StringComparison.OrdinalIgnoreCase))) AddTrackRow(table, row++);
        }

        bool cards = CardLook;   // a block with sections: main card, section cards, then the panel and over time
        if (filter.Length == 0 && owner is not null && EffectPanels.Has(blockType) && !cards) row = AddEffectPanel(table, row);
        if (filter.Length == 0 && owner is not null && component is not null && layout.Count > 0) row = AddComponentLayout(table, row);
        if (filter.Length == 0 && owner is not null && blockType is "drums" or "guitar" && template.ParameterSpecs.ContainsKey(blockType == "drums" ? "pattern" : "strum"))
        {
            row = AddStepEditor(table, row);
        }

        if (filter.Length == 0 && owner is not null && EngineChoice.Types.Contains(blockType) && template.ParameterSpecs.ContainsKey("engine")) row = AddEngineField(table, row);
        if (filter.Length == 0 && owner is not null && template.Dynamic) row = AddSeeds(table, row);
        if (!valuesFirst && filter.Length == 0 && owner is not null && !cards && (AutomationModel.Targets(template).Count > 0 || FadeModel.FadeableParameter(blockType) is not null))
        {
            row = AddAutomationRow(table, row);
        }
        if (shown.Count == 0 && (filter.Length == 0 || !SectionsMatch(filter)))
        {
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            TextBlock none = new()
            {
                Text = filter.Length == 0 ? "This block has no properties." : "No properties match.",
                Foreground = Muted,
                Margin = new Thickness(GutterWidth + 4, 4, 4, 4),
            };
            Grid.SetColumnSpan(none, 2);
            table.Children.Add(none);
            row++;
        }
        else if (CardLook && shown.Count > 0)   // nothing of the main card matches a search that finds section options
        {
            row = AddMainCard(table, row, shown);
        }
        else if (alphabetical)
        {
            foreach (TemplateParameterSpec p in shown.OrderBy(DisplayName, StringComparer.OrdinalIgnoreCase)) AddRow(table, row++, p, null, true);
        }
        else
        {
            foreach (string category in CategoryOrder)
            {
                List<TemplateParameterSpec> group = [.. shown.Where(p => Category(p) == category && !RatioWithCurve(p))];
                if (group.Count == 0) continue;
                bool open = filter.Length > 0 || !collapsed.Contains(category);
                List<UIElement> members = [];
                AddCategory(table, row++, category, open, filter.Length == 0, members);
                foreach (TemplateParameterSpec p in group) AddRow(table, row++, p, members, open);
            }
        }

        row = AddSectionRows(table, row);   // the sections of the block (plan instrument-depth D1), a category each; a search shows the options that match
        if (valuesFirst)
        {
            bool open = !collapsed.Contains("Block");
            List<UIElement> members = [];
            AddCategory(table, row++, "Block", open, true, members);
            int before = table.Children.Count;
            AddFacts();
            members.AddRange(table.Children.Cast<UIElement>().Skip(before));
            if (!open) foreach (UIElement member in members) member.Visibility = Visibility.Collapsed;
            if (!cards && (AutomationModel.Targets(template).Count > 0 || FadeModel.FadeableParameter(blockType) is not null)) row = AddAutomationRow(table, row);
        }

        if (cards && filter.Length == 0 && owner is not null)
        {
            if (EffectPanels.Has(blockType)) row = AddEffectPanel(table, row);
            if (AutomationModel.Targets(template).Count > 0 || FadeModel.FadeableParameter(blockType) is not null) row = AddAutomationRow(table, row);
        }

        // the controls of a plugin come under the rows of the block itself (plugin, version, preset, gain)
        if (owner is not null && filter.Length == 0) AddPluginRow(table, ref row);

        // The splitter between the name and the value column, over every row.
        GridSplitter splitter = new()
        {
            Width = 4,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Stretch,
            Background = Brushes.Transparent,
            ResizeDirection = GridResizeDirection.Columns,
            ResizeBehavior = GridResizeBehavior.CurrentAndNext,
            ShowsPreview = false,
        };
        Grid.SetRow(splitter, 0);
        Grid.SetColumn(splitter, 0);
        Grid.SetRowSpan(splitter, Math.Max(1, row));
        Panel.SetZIndex(splitter, 1);
        splitter.DragCompleted += (_, _) => { if (nameColumn.ActualWidth > 0) nameWidth = nameColumn.ActualWidth; };
        table.Children.Add(splitter);

        rowsTable = table;
        scroller.Content = filter.Length == 0 && KnobPlate() is { } plate ? new StackPanel { Children = { plate, table } } : table;
        ApplySelection();
    }

    private void AddCategory(Grid table, int row, string category, bool open, bool remember, List<UIElement> members)
    {
        table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        TextBlock glyph = new()
        {
            Text = open ? "▾" : "▸",
            Width = GutterWidth,
            TextAlignment = TextAlignment.Center,
            Foreground = Muted,
            VerticalAlignment = VerticalAlignment.Center,
        };
        TextBlock title = new()
        {
            Text = category,
            Foreground = TextBrush,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 0, 0),
        };
        StackPanel line = new() { Orientation = Orientation.Horizontal };
        line.Children.Add(glyph);
        line.Children.Add(title);
        Border header = new()
        {
            Background = StudioMaterials.On ? CategoryPlate : CategoryBack,
            Height = RowHeight,
            BorderBrush = GridLine,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Cursor = Cursors.Hand,
            Child = line,
        };
        bool state = open;
        header.MouseLeftButtonDown += (_, e) =>
        {
            state = !state;
            glyph.Text = state ? "▾" : "▸";
            foreach (UIElement member in members) member.Visibility = state ? Visibility.Visible : Visibility.Collapsed;
            if (remember)
            {
                if (state) collapsed.Remove(category);
                else collapsed.Add(category);
            }

            e.Handled = true;
        };
        Grid.SetRow(header, row);
        Grid.SetColumnSpan(header, 2);
        table.Children.Add(header);
    }

    // the (Name) row: the name of the block; Enter (or leaving the field) renames the block and every link and use of it in the song, as one change
    // the tint of the card, any block: a row of colour dots (as the web); the dot in use is ringed, a click on it takes the tint away
    private void AddTintRow(Grid table, int row)
    {
        table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        string current = BlockTints.NameOf(written.GetValueOrDefault("tint"));
        SongDocument? target = owner;
        string? name = block;
        TextBlock label = new()
        {
            Text = "tint",
            Foreground = TextBrush,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 2, 0),
            ToolTip = "Card colour",
        };
        Border gutter = new() { Width = GutterWidth, Background = CategoryBack };
        DockPanel.SetDock(gutter, Dock.Left);
        DockPanel nameLine = new();
        nameLine.Children.Add(gutter);
        nameLine.Children.Add(new Border { Background = Back, Child = label });
        Border nameCell = new() { MinHeight = RowHeight, BorderBrush = GridLine, BorderThickness = new Thickness(0, 0, 1, 1), Child = nameLine };
        System.Windows.Controls.Primitives.UniformGrid dots = new()
        {
            Columns = 8,
            Margin = new Thickness(2),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
        };
        System.Windows.Automation.AutomationProperties.SetName(dots, "Block tint");
        foreach ((string tint, Color colour) in BlockTints.All.Append((Name: "#", Colour: Colors.Transparent)).Append((Name: string.Empty, Colour: Colors.Transparent)))
        {
            bool reset = tint.Length == 0, custom = tint == "#", on = custom ? current.StartsWith('#') : tint == current && !reset;   // the last two: a colour of one's own, the default one
            string says = reset ? "default" : custom ? "custom" : tint;
            Border dot = new()
            {
                Width = 12,
                Height = 12,
                CornerRadius = new CornerRadius(6),
                Margin = new Thickness(1, 1, 1, 1),   // eight on one line (Z19)
                Background = !custom ? new SolidColorBrush(colour) : on && BlockTints.ColourOf(current) is { } own ? new SolidColorBrush(own) : ColourPicker.Hues(),
                BorderThickness = new Thickness(reset ? 1 : 2),
                BorderBrush = on || reset ? TextBrush : Brushes.Transparent,
            };
            if (reset) dot.Child = new System.Windows.Shapes.Line { X1 = 2, Y1 = 8, X2 = 8, Y2 = 2, Stroke = TextBrush, StrokeThickness = 1 };
            Button button = new()
            {
                Content = dot,
                Padding = new Thickness(0),
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                ToolTip = custom ? (on ? "Custom colour " + BlockTints.LabelOf(current) : "Custom colour") : on ? tint + " (click to take it away)" : reset ? "Default colour" : tint,
                IsEnabled = target is not null,
            };
            System.Windows.Automation.AutomationProperties.SetName(button, on ? says + " tint, chosen" : says + " tint");
            button.Click += (_, _) =>
            {
                if (target is null || name is null) return;
                if (custom)
                {
                    if (ColourPickerWindow.Ask(Window.GetWindow(this), BlockTints.ColourOf(current)) is { } made && made != current) target.SetTint(name, made);
                }
                else if (!reset) target.SetTint(name, BlockTints.Toggle(current, tint));
                else if (current.Length > 0) target.SetTint(name, null);
            };
            dots.Children.Add(button);
        }

        Border valueCell = new() { MinHeight = RowHeight, Background = Back, BorderBrush = GridLine, BorderThickness = new Thickness(0, 0, 0, 1), Child = dots };
        Grid.SetRow(nameCell, row);
        Grid.SetColumn(nameCell, 0);
        Grid.SetRow(valueCell, row);
        Grid.SetColumn(valueCell, 1);
        table.Children.Add(nameCell);
        table.Children.Add(valueCell);
    }

    // the sidechain of a block with a key input (plan F2, web sidechainRow): the blocks whose sound can drive it; "none" takes the connection away
    private void AddSidechainRow(Grid table, int row)
    {
        SongDocument target = owner!;
        AmpleDocument model = target.Parsed!;
        string name = block!;
        string? current = KeyEdits.Current(model, name);
        List<string> choices = ["none", .. KeyEdits.Candidates(model, model.Spec ?? specData!, name).Select(c => c.Block)];
        if (current is not null && !choices.Contains(current)) choices.Add(current);
        ComboBox choice = new()
        {
            ItemsSource = choices,
            SelectedItem = current ?? "none",
            Background = Back,
            Foreground = TextBrush,
            BorderThickness = new Thickness(0),
            FontWeight = current is null ? FontWeights.Normal : FontWeights.Bold,
            MinHeight = RowHeight - 1,
            VerticalContentAlignment = VerticalAlignment.Center,
            ItemContainerStyle = itemStyle,
            ToolTip = "Key input",
        };
        if (ComboTemplate is not null) choice.Template = ComboTemplate;
        System.Windows.Automation.AutomationProperties.SetName(choice, "Sidechain from");
        choice.SelectionChanged += (_, _) =>
        {
            string? chosen = choice.SelectedItem as string == "none" ? null : choice.SelectedItem as string;
            if (chosen == current) return;
            Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() => target.SetSidechain(name, chosen)));   // the panel is rebuilt by the change
        };
        AddPlainRow(table, row, "sidechain from", "The block whose sound drives the reduction (its sound is the key input).", current is not null, choice);
    }

    // the ratio of a compressor with a curve section sits in that section's group
    private bool RatioWithCurve(TemplateParameterSpec p) => p.Name == "ratio" && template?.Id == "compressor"
        && (SectionsOverride ?? owner?.Parsed?.Blocks.FirstOrDefault(b => b.Name == block)) is { Sections.Count: > 0 };

    // the settings of a compressor with sections for its panel (the transfer curve), or null: no sections, another block, or sections the reader refuses
    private static Ample.Audio.Voice.CompressorPatch? CompressorOf(SongDocument song, string name, TemplateSpec? template)
    {
        if (template is null || template.Id != "compressor" || song.Parsed?.Blocks.FirstOrDefault(b => b.Name == name) is not { Sections.Count: > 0 } node) return null;
        try
        {
            return Ample.Audio.Voice.SynthPatchReader.ReadCompressor(name, node.Sections, template.Sections);
        }
        catch (Ample.Core.Abstractions.AmpleException)
        {
            return null;
        }
    }

    // the settings of a limiter with sections for its panel (gain in, knee), or null
    private static Ample.Audio.Voice.LimiterPatch? LimiterOf(SongDocument song, string name, TemplateSpec? template)
    {
        if (template is null || template.Id != "limiter" || song.Parsed?.Blocks.FirstOrDefault(b => b.Name == name) is not { Sections.Count: > 0 } node) return null;
        try
        {
            return Ample.Audio.Voice.SynthPatchReader.ReadLimiter(name, node.Sections, template.Sections);
        }
        catch (Ample.Core.Abstractions.AmpleException)
        {
            return null;
        }
    }

    // the settings of a gate with sections for its panel, or null
    private static Ample.Audio.Voice.GatePatch? GateOf(SongDocument song, string name, TemplateSpec? template)
    {
        if (template is null || template.Id != "gate" || song.Parsed?.Blocks.FirstOrDefault(b => b.Name == name) is not { Sections.Count: > 0 } node) return null;
        try
        {
            return Ample.Audio.Voice.SynthPatchReader.ReadGate(name, node.Sections, template.Sections);
        }
        catch (Ample.Core.Abstractions.AmpleException)
        {
            return null;
        }
    }

    // the numbers of the bands that have a section in the shown peq
    private HashSet<int> PeqSectionBands()
    {
        Ample.Language.BlockNode? parsed = SectionsOverride ?? (block is null ? null : owner?.Parsed?.Blocks.FirstOrDefault(b => b.Name == block));
        // with sections (2.0) every band is edited in its rows of the section (greyed flat values), so no flat band row stays beside them
        return template?.Id != "peq" || parsed is null
            ? []
            : parsed.Sections.Count > 0 ? [1, 2, 3, 4, 5, 6, 7, 8] : [];
    }

    private static bool PeqFlatOfSectionBand(string name, HashSet<int> bands) =>
        name.Length > 5 && name.StartsWith("band", StringComparison.Ordinal) && char.IsDigit(name[4]) && name[5] == '_' && bands.Contains(name[4] - '0');

    // the sections of an eq 2.0 for its curve, or null
    private static Ample.Audio.Voice.EqPatch? EqOf(SongDocument song, string name, TemplateSpec? template)
    {
        if (template is null || template.Id != "eq" || song.Parsed?.Blocks.FirstOrDefault(b => b.Name == name) is not { Sections.Count: > 0 } node) return null;
        try
        {
            return Ample.Audio.Voice.SynthPatchReader.ReadEq(name, node.Sections, template.Sections);
        }
        catch (Ample.Core.Abstractions.AmpleException)
        {
            return null;
        }
    }

    // the sections of a peq 2.0 for its curve, or null: no sections, another block, or sections the reader refuses
    private static Ample.Audio.Voice.PeqPatch? PeqOf(SongDocument song, string name, TemplateSpec? template)
    {
        if (template is null || template.Id != "peq" || song.Parsed?.Blocks.FirstOrDefault(b => b.Name == name) is not { Sections.Count: > 0 } node) return null;
        try
        {
            return Ample.Audio.Voice.SynthPatchReader.ReadPeq(name, node.Sections, template.Sections);
        }
        catch (Ample.Core.Abstractions.AmpleException)
        {
            return null;
        }
    }

    // the panel of a common effect (plan F4): a plot and knobs over both columns, under a "Panel" category that can be folded like the others
    private int AddEffectPanel(Grid table, int row)
    {
        SongDocument target = owner!;
        string name = block!;
        PanelStamp made = stamp;   // the revision the panel shows (a kept panel moves it on)
        ProjectInfo? project = SongTime.Here(target.Parsed, name);
        EffectPanelContext context = new(
            blockType,
            written,
            template!.ParameterSpecs,
            project?.Tempo ?? 120,
            project?.BeatsPerBar ?? 4,
            changes =>
            {
                Write(target, made, () => target.SetParameters(name, changes));
            })
        {
            Song = project,
            Input = target.InputPeaks(name),   // the sound that comes in, after a build (F9: rewind, denoise, chop)
            Turned = PanelTurned,
            Audition = (parameter, value) => FuseChainHost.Preview(name, parameter, value),   // F4: a knob is heard while it turns when the block runs live
            LiveMeter = () => FuseChainHost.Meter(name),
            AuditionMany = values => FuseChainHost.PreviewMany(name, values),   // a handle that moves two parameters is heard as one change
            LiveReduction = () => FuseChainHost.Reduction(name),
            LiveSpectrum = () => FuseChainHost.Spectrum(name),
            PlayedReduction = () => target.ReductionAt(name, target.PlaySeconds),
            WatchPlay = h => target.PlayMoved += h,
            UnwatchPlay = h => target.PlayMoved -= h,
            Compressor = CompressorOf(target, name, template),
            Limiter = LimiterOf(target, name, template),
            Gate = GateOf(target, name, template),
            Peq = PeqOf(target, name, template),
            Eq = EqOf(target, name, template),
            GoLive = () => FuseChainHost.ListenTo(target, name),
            Block = name,
            LiveReason = target.Parsed is { } liveDoc && Playback.FusePlan.For(liveDoc, liveDoc.Spec ?? specData!, name) is { Live.Count: 0, Why.Length: > 0 } cannot ? cannot.Why : null,
            SectionValues = target.Parsed?.Blocks.FirstOrDefault(b => b.Name == name) is { } sectioned ? SectionRows.Values(sectioned) : new Dictionary<string, string>(),
            HasSections = target.Parsed?.Blocks.FirstOrDefault(b => b.Name == name) is { Sections.Count: > 0 },
            PlayBlock = () => target.PlayBlockAlone(name),
            PlaySeconds = () => target.PlaySeconds,
            InputAudio = () => target.InputAudioAsync(name),   // F9: the sung pitch of the autotune
        };
        if (EffectPanels.Build(context) is not { } panel) return row;
        panelKnobs.AddRange(FindKnobs(panel).Where(k => k.Learn?.Block == name));
        panelShow = context.Show;
        foreach (Knob knob in FindKnobs(panel).Where(k => k.Learn is not null))
        {
            string parameter = knob.Learn!.Name;
            ControlMenu.Attach(knob, () => new ControlFacts(knob.Label, () => knob.Text, () => knob.Value, knob.SetAndCommit)
            {
                Unit = knob.Unit,
                Min = knob.Min,
                Max = knob.Max,
                Default = CurveTargets.PlainNumber(template?.ParameterSpecs.GetValueOrDefault(parameter)?.Default, knob.Unit),
                Song = target,
                Block = name,
                Parameter = parameter,
            });
        }

        if (CardLook) return AddSpanning(table, row, "Panel", panel);
        const string category = "Panel";
        bool open = !collapsed.Contains(category);
        List<UIElement> members = [];
        AddCategory(table, row++, category, open, true, members);
        table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Border cell = new() { Background = Back, BorderBrush = GridLine, BorderThickness = new Thickness(0, 0, 0, 1), Child = panel, Visibility = open ? Visibility.Visible : Visibility.Collapsed };
        Grid.SetRow(cell, row);
        Grid.SetColumnSpan(cell, 2);
        Panel.SetZIndex(cell, 2);   // over the column splitter
        table.Children.Add(cell);
        members.Add(cell);
        return row + 1;
    }

    // the layout of a component (plan F5): its knobs, sliders, switches, choices and xy pads over both columns, under a "Controls" category
    private int AddComponentLayout(Grid table, int row)
    {
        SongDocument target = owner!;
        string name = block!;
        PanelStamp made = stamp;   // the revision the panel shows (a kept panel moves it on)
        FrameworkElement controls = ComponentLayout.Build(component!, layout, written, changes =>
        {
            Write(target, made, () => target.SetParameters(name, changes));
        }, (parameter, value) => FuseChainHost.Preview(name, parameter, value), _ => FuseChainHost.Meter(name) is { } meter ? meter.PeakOut : null,
            parameter => JamButton(target, name, parameter), values => FuseChainHost.PreviewMany(name, values), SongLearn.For(target, name));
        // F5: the live row of the controls (the meter of the block while it runs live in the chain that plays, else the Live button)
        StackPanel withLive = new();
        withLive.Children.Add(new LiveMeterStrip(() => FuseChainHost.Meter(name), () => FuseChainHost.ListenTo(target, name), false, name));
        withLive.Children.Add(controls);
        return AddSpanning(table, row, "Controls", withLive);
    }

    // the step editor of a sample instrument (plan F7): the drum grid of the pattern, or the strum rows of the guitar; the text is written bare, as the song has it
    private int AddStepEditor(Grid table, int row)
    {
        SongDocument target = owner!;
        string name = block!;
        PanelStamp made = stamp;   // the revision the panel shows (a kept panel moves it on)
        TemplateSpec shape = template!;
        IReadOnlyDictionary<string, string> values = written;
        string Current(string key) => values.TryGetValue(key, out string? v) ? v : shape.ParameterSpecs.TryGetValue(key, out TemplateParameterSpec? p) ? p.Default : string.Empty;
        double beats = SongTime.Here(target.Parsed, name)?.BeatsPerBar ?? 4;
        int width = StepPatterns.StepsOfBlock(Current("steps"), beats);
        void Commit(IReadOnlyList<(string Name, string Value)> changes)
        {
            Write(target, made, () => target.SetParameters(name, changes));
        }

        bool drums = blockType == "drums";
        StepEditorContext context = new(target.Path + "\n" + name, Current, width, beats, Commit)
        {
            Lit = StudioMaterials.On ? target.GroupColours.OfBlock(name) : null,
            Kit = drums ? DrumKitVoices.Of(target.ProjectRoot, Current("kit")) : null,
            Listen = target.ListenToSample,
            ListenVoice = drums ? voice => target.ListenToVoice(name, voice) : null,
            Loop = () => target.RequestBlockLoop(name),
            Looping = target.LoopingBlock == name,
            Written = values,
            Version = target.Parsed is { } song && song.Blocks.FirstOrDefault(b => b.Name == name) is { } node
                ? AmpleVersions.OfBlock(node, AmpleVersions.Of(song.Project)) : AmpleVersions.Current,
        };
        FrameworkElement editor = drums ? StepEditors.Drums(context) : StepEditors.Strum(context);
        return AddSpanning(table, row, "Steps", editor);
    }

    // the engine of an ACE block (plan F8): a place and a model, written as engine "route:model" (the project default takes the line away)
    private int AddEngineField(Grid table, int row)
    {
        SongDocument target = owner!;
        string name = block!;
        PanelStamp made = stamp;   // the revision the panel shows (a kept panel moves it on)
        FrameworkElement field = EngineChoice.Field(blockType, written.GetValueOrDefault("engine"), EngineServersOf?.Invoke(), text =>
        {
            Write(target, made, () => target.SetParameter(name, "engine", text));
        });
        return AddSpanning(table, row, "Engine", field);
    }

    // the automation editor (plan I5) and the fade editor (I6) of the parameters that can change over time, from the Properties grid
    private System.Windows.Controls.Primitives.ButtonBase LitButton(string text)
    {
        if (!CardLook) return new Button { Content = text, Padding = new Thickness(6, 1, 6, 1), Margin = new Thickness(0, 0, 6, 2) };
        System.Windows.Controls.Primitives.ToggleButton b = new() { Content = text, Template = Skin.Lit(), Margin = new Thickness(0, 0, 6, 4), Padding = new Thickness(10, 4, 10, 4) };
        b.Click += (_, _) => b.IsChecked = false;
        return b;
    }

    private int AddAutomationRow(Grid table, int row)
    {
        SongDocument target = owner!;
        string name = block!;
        WrapPanel buttons = new() { Margin = new Thickness(6, 4, 6, 6) };
        System.Windows.Automation.AutomationProperties.SetName(buttons, "Over time");
        BlockNode? shownNode = target.Parsed?.Blocks.FirstOrDefault(b => b.Name == name);
        IReadOnlyList<CurveTarget> targets = [.. AutomationModel.Targets(template).Where(t =>
            (!MixChannels.Has(blockType) || MixChannels.Shown(shownNode, t.Name)) && !SectionRows.IsDead(shownNode, t.Name))];
        foreach (CurveTarget curve in targets.Take(targets.Count > 4 ? 3 : 4))
        {
            string p = curve.Name;
            System.Windows.Controls.Primitives.ButtonBase automate = LitButton($"Automate {p}…");
            System.Windows.Automation.AutomationProperties.SetName(automate, $"Automate {p}");
            automate.Click += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() => target.EditAutomation(name, p)));
            buttons.Children.Add(automate);
        }

        if (targets.Count > 4)
        {
            System.Windows.Controls.Primitives.ButtonBase more = LitButton("More…");
            System.Windows.Automation.AutomationProperties.SetName(more, "Automate more");
            more.Click += (_, _) => target.ShowAutomationMenu(name, targets, more);
            buttons.Children.Add(more);
        }

        if (FadeModel.FadeableParameter(blockType) is { } fadeable)
        {
            System.Windows.Controls.Primitives.ButtonBase fade = LitButton($"Fade {fadeable}…");
            System.Windows.Automation.AutomationProperties.SetName(fade, $"Fade {fadeable}");
            fade.Click += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() => target.EditFade(name, fadeable)));
            buttons.Children.Add(fade);
        }

        return AddSpanning(table, row, "Over time", buttons);
    }

    // the seeds and the freeze ladder of a dynamic block (plan I8), and its variants (I9)
    private int AddSeeds(Grid table, int row)
    {
        SongDocument target = owner!;
        string name = block!;
        if (target.Parsed?.Blocks.FirstOrDefault(b => b.Name == name) is not { } node) return row;
        PanelStamp made = stamp;   // the revision the panel shows (a kept panel moves it on)
        FrameworkElement panel = SeedsPanel.Build(
            node,
            template!,
            target.Controls,
            level =>
            {
                Write(target, made, () => target.SetFreezeLevel(name, level));
            },
            target.Say,
            kind => target.OpenVariants(name, kind));
        return AddSpanning(table, row, "Seeds and freeze", panel);
    }

    /// <summary>Gets or sets what tells the engine field about the ACE servers (Faer, model files), or null when nothing is known (F8: the native session does not ask them yet).</summary>
    public Func<EngineServers?>? EngineServersOf { get; set; }

    // the lines a plugin block shows with its own controls, and those controls; a build without plugins has none
    partial void PluginLaidOut(ref ISet<string> laidOut);

    partial void AddPluginRow(Grid table, ref int row);

    // the state or notice of a plugin block, at the top of the panel
    partial void AddPluginStatusRow(Grid table, ref int row);

    // a folding category with one element over both columns
    private bool CardLook => owner?.Parsed?.Blocks.FirstOrDefault(b => b.Name == block) is { Sections.Count: > 0 };

    private int AddSpanning(Grid table, int row, string category, FrameworkElement content)
    {
        if (CardLook)
        {
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            string icon = category == "Over time" ? "over" : "panel";
            Border card = Skin.Card(icon, category, new StackPanel(), content, Skin.Accent(icon, Skin.ThemeAccent(this)));
            card.Margin = new Thickness(4, 4, 4, 6);
            Grid.SetRow(card, row);
            Grid.SetColumnSpan(card, 2);
            Panel.SetZIndex(card, 2);
            table.Children.Add(card);
            return row + 1;
        }

        bool open = !collapsed.Contains(category);
        List<UIElement> members = [];
        AddCategory(table, row++, category, open, true, members);
        table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Border cell = new() { Background = Back, BorderBrush = GridLine, BorderThickness = new Thickness(0, 0, 0, 1), Child = content, Visibility = open ? Visibility.Visible : Visibility.Collapsed };
        Grid.SetRow(cell, row);
        Grid.SetColumnSpan(cell, 2);
        Panel.SetZIndex(cell, 2);   // over the column splitter
        table.Children.Add(cell);
        members.Add(cell);
        return row + 1;
    }

    // a row with a fixed name (not a template parameter) and an editor in the value column
    private void AddPlainRow(Grid table, int row, string label, string tip, bool bold, FrameworkElement editor)
    {
        table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        TextBlock nameText = new()
        {
            Text = label,
            FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
            Foreground = bold ? TextBrush : Muted,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 2, 0),
            ToolTip = tip,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Border gutter = new() { Width = GutterWidth, Background = CategoryBack };
        DockPanel.SetDock(gutter, Dock.Left);
        DockPanel nameLine = new();
        nameLine.Children.Add(gutter);
        nameLine.Children.Add(new Border { Background = Back, Child = nameText });
        Border nameCell = new() { MinHeight = RowHeight, BorderBrush = GridLine, BorderThickness = new Thickness(0, 0, 1, 1), Child = nameLine };
        Border valueCell = new() { MinHeight = RowHeight, Background = Back, BorderBrush = GridLine, BorderThickness = new Thickness(0, 0, 0, 1), Child = editor };
        Grid.SetRow(nameCell, row);
        Grid.SetColumn(nameCell, 0);
        Grid.SetRow(valueCell, row);
        Grid.SetColumn(valueCell, 1);
        table.Children.Add(nameCell);
        table.Children.Add(valueCell);
    }

    private void AddNameRow(Grid table, int row)
    {
        table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        string current = block ?? string.Empty;
        SongDocument? target = owner;
        TextBlock nameText = new()
        {
            Text = "(Name)",
            FontWeight = FontWeights.Bold,
            Foreground = TextBrush,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 2, 0),
            ToolTip = "Block name; a new name updates every use (Undo reverts)",
        };
        Border gutter = new() { Width = GutterWidth, Background = CategoryBack };
        DockPanel.SetDock(gutter, Dock.Left);
        DockPanel nameLine = new();
        nameLine.Children.Add(gutter);
        nameLine.Children.Add(new Border { Background = Back, Child = nameText });
        Border nameCell = new() { MinHeight = RowHeight, BorderBrush = GridLine, BorderThickness = new Thickness(0, 0, 1, 1), Child = nameLine };
        TextBox box = new()
        {
            Text = current,
            Background = Back,
            Foreground = TextBrush,
            CaretBrush = TextBrush,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(2, 1, 2, 1),
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        System.Windows.Automation.AutomationProperties.SetName(box, "Block name property");
        bool committing = false;
        void Commit()
        {
            if (committing || target is null) return;
            string next = box.Text.Trim();
            if (next.Length == 0 || next == current) { box.Text = current; return; }
            committing = true;
            string? refused;
            try
            {
                refused = target.RenameBlock(current, next);   // the panel shows the block again under its new name when the song is checked
            }
            finally
            {
                committing = false;
            }
            if (refused is null)
            {
                current = next;   // leaving the field after Enter must not rename the old name a second time
                return;
            }

            box.Text = current;
            box.ToolTip = refused;   // the status bar says it too (the edit path reports a refused edit)
        }

        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Commit(); e.Handled = true; }
            else if (e.Key == Key.Escape) { box.Text = current; e.Handled = true; }
        };
        box.LostKeyboardFocus += (_, _) => Commit();
        Border valueCell = new() { MinHeight = RowHeight, Background = Back, BorderBrush = GridLine, BorderThickness = new Thickness(0, 0, 0, 1), Child = box };
        Grid.SetRow(nameCell, row);
        Grid.SetColumn(nameCell, 0);
        Grid.SetRow(valueCell, row);
        Grid.SetColumn(valueCell, 1);
        table.Children.Add(nameCell);
        table.Children.Add(valueCell);
    }

    // the button next to a parameter that can change over the song: choose a control (a follow, curve or map block) that steers it; it is marked while a control steers it
    private static FrameworkElement WithSteerButton(FrameworkElement editor, SongDocument song, string block, string parameter)
    {
        (string Block, string Output)? current = song.Parsed is { } model ? ControlSteering.Current(model, block, parameter) : null;
        Button steer = new()
        {
            Content = "⌇",
            Width = 22,
            Padding = new Thickness(0),
            Margin = new Thickness(2, 1, 1, 1),
            ToolTip = current is { } now ? $"Steered by {now.Block}.{now.Output}: choose another control or disconnect" : $"Steer {parameter} with a control (a follow, curve or map block)",
            FontWeight = current is null ? FontWeights.Normal : FontWeights.Bold,
        };
        if (current is not null) steer.SetResourceReference(Control.ForegroundProperty, "Accent");
        System.Windows.Automation.AutomationProperties.SetName(steer, $"Steer {parameter} with a control");
        steer.Click += (_, _) => song.ChooseControl(block, parameter, Window.GetWindow(steer));
        DockPanel line = new() { LastChildFill = true };
        DockPanel.SetDock(steer, Dock.Right);
        line.Children.Add(steer);
        line.Children.Add(editor);
        return line;
    }

    private void AddRow(Grid table, int row, TemplateParameterSpec p, List<UIElement>? members, bool visible)
    {
        table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        bool isWritten = written.TryGetValue(p.Name, out string? v);
        string value = isWritten && v is not null ? v : p.Default;

        TextBlock nameText = new()
        {
            Text = DisplayName(p),
            FontWeight = isWritten ? FontWeights.Bold : FontWeights.Normal,
            Foreground = isWritten ? TextBrush : Muted,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(4, 0, 2, 0),
            ToolTip = p.Name,
        };
        Border nameBack = new() { Background = Back, Child = nameText };
        if (owner is { } curved && block is { } curvedBlock) CurveMark.Attach(nameBack, () => curved.FollowsCurve(curvedBlock, p.Name), () => curved.EditAutomation(curvedBlock, p.Name));
        Border gutter = new() { Width = GutterWidth, Background = CategoryBack };
        DockPanel.SetDock(gutter, Dock.Left);
        DockPanel nameLine = new();
        nameLine.Children.Add(gutter);
        nameLine.Children.Add(nameBack);
        Border nameCell = new() { MinHeight = RowHeight, BorderBrush = GridLine, BorderThickness = new Thickness(0, 0, 1, 1), Child = nameLine };

        FrameworkElement editor = Editor(p, value, isWritten, out Control focus);
        if (System.Windows.Automation.AutomationProperties.GetName(focus).Length == 0) System.Windows.Automation.AutomationProperties.SetName(focus, p.Name + " value");
        if (IsJam(p.Name) && owner is { } jamSong && block is { } jamBlock) editor = WithJamButton(editor, jamSong, jamBlock, p.Name);
        if (blockType == "midi-clip" && p.Name == "loop" && owner is { } loopSong && block is { } loopBlock) editor = WithLoopSwitch(editor, loopSong, loopBlock, value);
        if (p.Automatable && owner is { } song && block is { } steered) editor = WithSteerButton(editor, song, steered, p.Name);   // plan C1: steer it with a control
        Border valueCell = new() { MinHeight = RowHeight, Background = Back, BorderBrush = GridLine, BorderThickness = new Thickness(0, 0, 0, 1), Child = editor };

        nameCell.MouseLeftButtonDown += (_, e) =>
        {
            Select(p.Name);
            if (e.ClickCount == 2) focus.Focus();
        };
        if (block is { } asked)
        {
            // Koda can be pointed at the row: the field of this block, with the value it has now
            Func<KodaItem?> field = () => KodaItems.Field(asked, blockType, p.Name, written.TryGetValue(p.Name, out string? now) && now is not null ? now : p.Default);
            KodaTargets.SetItem(nameCell, field);
            KodaTargets.SetItem(valueCell, field);
        }
        valueCell.PreviewMouseLeftButtonDown += (_, _) => Select(p.Name);
        valueCell.GotKeyboardFocus += (_, _) => Select(p.Name);

        Grid.SetRow(nameCell, row);
        Grid.SetColumn(nameCell, 0);
        Grid.SetRow(valueCell, row);
        Grid.SetColumn(valueCell, 1);
        if (!visible)
        {
            nameCell.Visibility = Visibility.Collapsed;
            valueCell.Visibility = Visibility.Collapsed;
        }

        members?.Add(nameCell);
        members?.Add(valueCell);
        table.Children.Add(nameCell);
        table.Children.Add(valueCell);
        rowParts[p.Name] = new RowParts(nameBack, nameText, valueCell, focus, p, isWritten);
    }

    /// <summary>The inline editor of a value; the value rules are those of the song (unit text, step decimals, quoted multiline text).</summary>
    private FrameworkElement Editor(TemplateParameterSpec p, string value, bool isWritten, out Control focus)
    {
        string blockName = block ?? string.Empty;
        SongDocument? target = owner;
        PanelStamp made = stamp;   // the revision the panel shows (a kept panel moves it on)
        string type = blockType;
        FontWeight weight = isWritten ? FontWeights.Bold : FontWeights.Normal;
        string bare = value.Trim().Trim('"');
        if (p.Options is { Count: > 0 } options)
        {
            // the voice of the speech block can be emptied: "(default)" takes the line away
            bool speechVoice = blockType == "speech" && p.Name == "voice";
            ComboBox choice = new()
            {
                ItemsSource = speechVoice ? [NoVoice, .. options] : options,
                SelectedItem = speechVoice && !isWritten ? NoVoice : options.Contains(bare) ? bare : null,
                Background = Back,
                Foreground = TextBrush,
                BorderThickness = new Thickness(0),
                FontWeight = weight,
                MinHeight = RowHeight - 1,
                VerticalContentAlignment = VerticalAlignment.Center,
                ItemContainerStyle = itemStyle,
            };
            if (ComboTemplate is not null) choice.Template = ComboTemplate;
            OptionFade choiceFade = OptionFade.Of(OptionLimits.Of(type, p), isWritten ? value : string.Empty, p.Default);
            OptionFadeLook.Apply(choice, choiceFade);
            string? sentChoice = null;
            choice.SelectionChanged += (_, _) =>
            {
                if (choice.SelectedItem is string chosen && chosen != (sentChoice ?? bare))
                {
                    sentChoice = chosen;
                    OptionFadeLook.Moved(choice, choiceFade);
                    if (blockType == "speech" && p.Name == "engine" && target is not null)
                    {
                        // the lines that belong to flite go with the engine, as the speech panel does it: one change that Undo takes back
                        target.SetParameters(blockName, SpeechModel.VoiceChanges(chosen, written, false, string.Empty));
                    }
                    else if (speechVoice && chosen == NoVoice)
                    {
                        if (isWritten) target?.SetParameters(blockName, [(p.Name, string.Empty)]);
                    }
                    else if (speechVoice && target is not null && written.GetValueOrDefault("engine")?.Trim('"') != "flite")
                    {
                        // a voice belongs to flite: choosing one chooses the engine too
                        target.SetParameters(blockName, SpeechModel.VoiceChanges(chosen == "kal16" ? "flite" : "flite:" + chosen, written, false, string.Empty));
                    }
                    else
                    {
                        Raise(target, made, blockName, p.Name, chosen);
                    }
                }
            };
            focus = choice;
            return choice;
        }

        if (p.Kind == "number" && p.Min is double min && p.Max is double max && max > min && !Automation(bare))
        {
            // one rule for every control (OptionValues): the slider and the box write only valid values; an invalid value in the song fades the row (OptionFade)
            OptionLimits limits = OptionLimits.Of(type, p);
            int decimals = OptionValues.Decimals(limits, Decimals(type, p));
            OptionFade fade = OptionFade.Of(limits, isWritten ? value : string.Empty, p.Default, decimals);
            double current = fade.Start;
            bool unset = !isWritten && string.IsNullOrEmpty(p.Default);   // the block works it out: no number stands for that
            string shown = unset ? string.Empty : fade.Faded ? fade.Raw : OptionValues.NearestText(limits, current, decimals);
            string? sent = null;
            TextBox number = ValueBox(shown, weight);
            TextBlock unit = new() { Text = p.Unit ?? string.Empty, Foreground = Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 6, 0) };
            Slider slider = new()
            {
                Minimum = min,
                Maximum = max,
                Value = current,
                SmallChange = p.Step ?? Math.Pow(10, -decimals),
                LargeChange = (max - min) / 10,
                Width = 64,
                Height = RowHeight - 4,
                VerticalAlignment = VerticalAlignment.Center,
                IsMoveToPointEnabled = true,
                Margin = new Thickness(0, 0, 4, 0),
                ToolTip = OptionValues.RangeText(limits),
            };
            if (SliderTemplate is not null) slider.Template = SliderTemplate;
            Grid line = new();
            OptionEntry? entry = null;
            string TextOf(string valid)
            {
                string? unitText = limits.WrittenUnit;   // GM program and bank are labels: a song writes the number alone (AMP2110)
                return valid + (string.IsNullOrEmpty(unitText) || unitText == "%" ? (unitText ?? string.Empty) : " " + unitText);
            }

            DialAudition heard = new();   // the live chain hears the slider while it is dragged; Esc lets it hear the written value again
            string startText = TextOf(OptionValues.NearestText(limits, current, decimals));
            heard.Begin(startText);
            void Commit(double v)
            {
                string valid = OptionValues.NearestText(limits, v, decimals);
                heard.Released();
                heard.Begin(startText);
                if (!fade.ShouldWrite(valid, shown)) return;
                string text = TextOf(valid);
                if ((sent is null && !fade.Faded && text.Trim() == bare) || text == sent) return;
                sent = text;
                OptionFadeLook.Moved(line, fade);
                entry?.Wrote(valid);
                Raise(target, made, blockName, p.Name, text);
                // what is written now is what a second turn starts from and what Esc puts back (until the check rebuilds the panel)
                current = v;
                shown = valid;
                startText = text;
                heard.Begin(startText);
            }

            ControlMenu.Attach(slider, () => new ControlFacts(p.Name, () => TextOf(shown), () => current, v =>
            {
                slider.Value = v;
                Commit(v);
            })
            { Unit = p.Unit ?? string.Empty, Min = min, Max = max, Default = CurveTargets.PlainNumber(p.Default, p.Unit), Song = target, Block = blockName, Parameter = p.Name });

            void Revert()
            {
                if (heard.Cancelled() is { } back)
                {
                    FuseChainHost.Preview(blockName, p.Name, back);
                    KnobTape.Cancel(blockName, p.Name);   // a recording forgets the movement that was taken back
                }

                heard.Begin(startText);
                slider.Value = current;
                number.Text = shown;
                number.SelectAll();
            }

            bool gm = p.Unit == "GM program";
            if (gm)
            {
                // the name of the instrument stands where the unit would; a click on it opens the 16 families
                unit.Text = GmPrograms.NameOf((int)current);
                unit.Cursor = Cursors.Hand;
                unit.ToolTip = "Choose an instrument";
                unit.MouseLeftButtonUp += (_, _) =>
                {
                    ContextMenu families = new() { PlacementTarget = unit, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
                    for (int family = 0; family < GmPrograms.Families.Count; family++)
                    {
                        MenuItem group = new() { Header = GmPrograms.Families[family] };
                        for (int program = family * 8; program < (family * 8) + 8; program++)
                        {
                            int chosen = program;
                            MenuItem item = new() { Header = $"{chosen}  {GmPrograms.NameOf(chosen).Replace("_", "__", StringComparison.Ordinal)}", IsChecked = chosen == (int)current };
                            item.Click += (_, _) =>
                            {
                                slider.Value = chosen;
                                Commit(chosen);
                            };
                            group.Items.Add(item);
                        }

                        families.Items.Add(group);
                    }

                    families.IsOpen = true;
                };
            }

            slider.ValueChanged += (_, e) =>
            {
                number.Text = OptionValues.NearestText(limits, e.NewValue, decimals);
                if (gm) unit.Text = GmPrograms.NameOf((int)Math.Round(e.NewValue));
                if (slider.IsMouseCaptureWithin && heard.Moved(TextOf(OptionValues.NearestText(limits, e.NewValue, decimals))) is { } now)
                {
                    FuseChainHost.Preview(blockName, p.Name, now);   // heard while it is dragged when the block runs live (written on release)
                }

                RowTurned(p.Name, slider, e.NewValue, TextOf(OptionValues.NearestText(limits, e.NewValue, decimals)));
            };
            LearnHook? learn = SongLearn.For(target, blockName);
            void ShowLearned(double place, string text) => slider.Value = OptionValues.Judge(limits, text).Number ?? slider.Value;
            learn?.Invoke(slider, p.Name, ShowLearned);
            slider.PreviewMouseUp += (_, _) => Commit(slider.Value);
            slider.KeyUp += (_, e) =>
            {
                if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down or Key.PageUp or Key.PageDown or Key.Home or Key.End) Commit(slider.Value);
                else if (e.Key == Key.Escape) Revert();
            };
            // a typed entry is written only when it is valid; Enter on an invalid one keeps it with the reason, Esc or leaving the box puts the value back
            entry = new(limits, shown);
            OptionEntryBox.Attach(number, entry, text =>
            {
                sent = text;
                OptionFadeLook.Moved(line, fade);
                Raise(target, made, blockName, p.Name, text);
            }, text =>
            {
                if (Typed(limits, text) is double at) slider.Value = at;
                number.Text = UnitValues.Bare(text, limits.WrittenUnit).Trim().TrimEnd('%');
                entry.Wrote(number.Text);
            });

            OptionFadeLook.Apply(line, fade);
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 24 });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(number, 0);
            Grid.SetColumn(unit, 1);
            Grid.SetColumn(slider, 2);
            line.Children.Add(number);
            line.Children.Add(unit);
            line.Children.Add(slider);
            focus = number;
            bool turned = !gm && !unset && max - min <= MostTurned;
            if (blockName == block) AddTwin(p.Name, slider, (v, _) => { if (!unset) slider.Value = v; });
            if (StudioMaterials.On && target is not null && turned) turns.Add(new Turn(
                p.Name, isWritten, slider, () => Commit(slider.Value), v => heard.Moved(TextOf(OptionValues.NearestText(limits, v, decimals))), blockName,
                v => TextOf(OptionValues.NearestText(limits, v, decimals)), OptionValues.RangeText(limits),
                knob => learn?.Invoke(knob, p.Name, ShowLearned)));
            return line;
        }

        string original = p.Multiline ? bare.Replace("\\n", "\n", StringComparison.Ordinal) : value;
        TextBox field = ValueBox(original, weight);
        if (p.Multiline)
        {
            field.AcceptsReturn = true;
            field.TextWrapping = TextWrapping.Wrap;
            field.MaxHeight = 120;
            field.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            field.VerticalContentAlignment = VerticalAlignment.Top;
            field.Padding = new Thickness(2, 3, 2, 3);
            field.ToolTip = "Ctrl+Enter writes, Esc reverts";
        }

        if (!string.IsNullOrEmpty(p.Placeholder) && field.ToolTip is null) field.ToolTip = p.Placeholder;
        string? sentText = null;
        OptionLimits fieldLimits = OptionLimits.Of(type, p);
        OptionFade fieldFade = OptionFade.Of(fieldLimits, isWritten ? value : string.Empty, p.Default);
        OptionFadeLook.Apply(field, fieldFade);
        void CommitText()
        {
            if (field.Text == original) return;
            string text = p.Multiline
                ? "\"" + field.Text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal) + "\""
                : field.Text.Trim();
            if (text == (sentText ?? value.Trim())) return;
            sentText = text;
            Raise(target, made, blockName, p.Name, text);
        }

        if (fieldLimits.Kind == "number" && !p.Multiline)
        {
            // a number without a slider: the same entry rules as every value box (OptionEntry)
            OptionEntryBox.Attach(field, new OptionEntry(fieldLimits, original.Trim()), text =>
            {
                if (text == (sentText ?? value.Trim())) return;
                sentText = text;
                OptionFadeLook.Moved(field, fieldFade);
                Raise(target, made, blockName, p.Name, text);
            });
        }
        else
        {
            field.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter && (!p.Multiline || Keyboard.Modifiers == ModifierKeys.Control))
                {
                    CommitText();
                    e.Handled = true;
                }
                else if (e.Key == Key.Escape)
                {
                    field.Text = original;
                    field.SelectAll();
                    e.Handled = true;
                }
            };
            field.LostKeyboardFocus += (_, _) => CommitText();
        }

        focus = field;

        // The "…" button opens the value in a large editor window: always for a text, a multiline text and the notes of a clip, else only while the value
        // is longer than the column shows (it comes and goes with the width of the column).
        bool fileKind = p.Kind == "file" && target is not null;
        bool kitPicker = blockType == "drums" && p.Name == "kit" && target is not null;
        bool longKind = p.Multiline || p.Kind == "text" || p.Name == "notes";
        Button more = MoreButton();
        more.Visibility = longKind || fileKind || kitPicker ? Visibility.Visible : Visibility.Collapsed;
        if ((fileKind || p.Kind == "sampleset") && target is not null && isWritten && ProjectFileList.IsMissing(target.ProjectRoot, value, p.Kind == "sampleset"))
        {
            // a path the song cannot read (not there, or outside the project) is flagged as the web does (aria-invalid)
            field.BorderThickness = new Thickness(1);
            field.BorderBrush = MissingBrush;
            field.ToolTip = p.Kind == "sampleset" ? "This folder is not in the project." : "This file is not in the project.";
            System.Windows.Automation.AutomationProperties.SetHelpText(field, "missing");
        }

        if (fileKind)
        {
            more.ToolTip = "Choose a file";
            more.Click += (_, _) =>
            {
                ContextMenu files = new() { PlacementTarget = more, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, MaxHeight = 360 };
                MenuItem browse = new() { Header = "Browse…", ToolTip = "Copied into the project" };
                browse.Click += (_, _) => _ = target!.BrowseFileAsync(blockName, p.Name, p.Accept, Window.GetWindow(this));
                files.Items.Add(browse);
                MenuItem folder = new() { Header = "Browse into a new folder…", ToolTip = "New folder in the project" };
                folder.Click += (_, _) =>
                {
                    if (Window.GetWindow(this) is MainWindow main && main.AskName("New folder", "Name of the new folder (for example samples/kit):", "samples/new-folder", _ => null) is { } name)
                    {
                        _ = target!.BrowseIntoNewFolderAsync(blockName, p.Name, p.Accept, name, main);
                    }
                };
                files.Items.Add(folder);
                MenuItem none = new() { Header = "No file", IsEnabled = isWritten, ToolTip = "Remove the line" };
                none.Click += (_, _) => target!.RemoveParameter(blockName, p.Name);
                files.Items.Add(none);
                files.Items.Add(new Separator());
                IReadOnlyList<string> offered = target!.ProjectFiles(p.Accept);
                if (offered.Count == 0) files.Items.Add(new MenuItem { Header = "No matching file in the project", IsEnabled = false });
                foreach (string path in offered)
                {
                    MenuItem item = new() { Header = path.Replace("_", "__", StringComparison.Ordinal), IsChecked = path == bare };
                    item.Click += (_, _) =>
                    {
                        field.Text = ProjectFileList.Written(path);
                        CommitText();
                    };
                    files.Items.Add(item);
                }

                files.IsOpen = true;
            };
        }

        if (kitPicker)
        {
            more.ToolTip = "Choose a built-in kit or a sample folder of the project";
            System.Windows.Automation.AutomationProperties.SetName(more, "Choose kit");
            more.Focusable = true;   // reachable by keyboard and by UI Automation
            more.Click += (_, _) =>
            {
                ContextMenu kits = new() { PlacementTarget = more, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, MaxHeight = 360 };
                foreach ((string name, string description) in Ample.Language.DrumKitCatalog.All)
                {
                    MenuItem item = new() { Header = name.Replace("_", "__", StringComparison.Ordinal) + "  -  " + description, IsChecked = name == bare };
                    System.Windows.Automation.AutomationProperties.SetName(item, name);
                    item.Click += (_, _) =>
                    {
                        field.Text = name;
                        CommitText();
                    };
                    kits.Items.Add(item);
                }

                foreach (string voiceBlock in target!.Parsed?.Blocks.Where(b => b.Type == "drum-voice" && b.Name != blockName).Select(b => b.Name).Distinct() ?? [])
                {
                    string source = "synth:" + voiceBlock;
                    MenuItem item = new() { Header = source.Replace("_", "__", StringComparison.Ordinal) + "  -  drum voice block", IsChecked = source == bare };
                    System.Windows.Automation.AutomationProperties.SetName(item, source);
                    item.Click += (_, _) =>
                    {
                        field.Text = source;
                        CommitText();
                    };
                    kits.Items.Add(item);
                }

                kits.Items.Add(new Separator());
                MenuItem folderItem = new() { Header = "Other kit...", ToolTip = "Sample folder or .ampledrum file" };
                folderItem.Click += (_, _) =>
                {
                    Select(p.Name);
                    string? edited = EditInWindow(DisplayName(p), p.Name, field.Text, false);
                    if (edited is null) return;
                    field.Text = edited;
                    CommitText();
                };
                kits.Items.Add(folderItem);
                kits.IsOpen = true;
            };
        }

        if (!fileKind && !kitPicker) more.Click += (_, _) =>
        {
            Select(p.Name);
            string? edited = EditInWindow(DisplayName(p), p.Name, field.Text, p.Multiline);
            if (edited is null) return;
            field.Text = edited;
            CommitText();
        };
        if (!longKind && !kitPicker)
        {
            void UpdateMore() => more.Visibility = Overflows(field) ? Visibility.Visible : Visibility.Collapsed;
            field.SizeChanged += (_, _) => UpdateMore();
            field.TextChanged += (_, _) => UpdateMore();
        }

        Grid row = new();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 24 });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(field, 0);
        Grid.SetColumn(more, 1);
        row.Children.Add(field);
        row.Children.Add(more);
        return row;
    }

    /// <summary>The small "…" button at the right of a value row.</summary>
    private Button MoreButton()
    {
        Button more = new()
        {
            Content = "…",
            Width = 20,
            Height = RowHeight - 3,
            Padding = new Thickness(0),
            Margin = new Thickness(1, 1, 2, 1),
            VerticalAlignment = VerticalAlignment.Top,
            Focusable = false,
            ToolTip = "Edit in a larger window (Ctrl+Enter: OK, Esc: Cancel)",
        };
        if (TryFindResource("ToolButton") is Style flat) more.Style = flat;   // flat like the toolbar; the local values above win over its setters
        return more;
    }

    /// <summary>True when the text of a one-line box is wider than the box shows.</summary>
    private static bool Overflows(TextBox box)
    {
        if (box.ActualWidth <= 0 || box.Text.Length == 0) return false;
        if (box.Text.Contains('\n', StringComparison.Ordinal)) return true;
        FormattedText measured = new(
            box.Text,
            CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            new Typeface(box.FontFamily, box.FontStyle, box.FontWeight, box.FontStretch),
            box.FontSize,
            Brushes.Black,
            VisualTreeHelper.GetDpi(box).PixelsPerDip);
        return measured.WidthIncludingTrailingWhitespace > box.ActualWidth - box.Padding.Left - box.Padding.Right - 6;
    }

    /// <summary>
    /// Opens a value in a dark modal editor window (a large monospace box with wrapping); returns the new text, or null on Cancel. A multiline value keeps
    /// its real line breaks (the caller writes them back as \n inside quotes); a one-line value gets its line breaks turned into spaces.
    /// </summary>
    private string? EditInWindow(string label, string name, string text, bool multiline)
    {
        Window? owner = Window.GetWindow(this);
        Window dialog = new()
        {
            Title = (block is null ? string.Empty : block + ": ") + label,
            Width = 680,
            Height = multiline ? 460 : 280,
            MinWidth = 360,
            MinHeight = 200,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.CanResizeWithGrip,
            WindowStyle = WindowStyle.ToolWindow,
            ShowInTaskbar = false,
            Background = ChromeBack,
            Foreground = TextBrush,
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 12,
        };
        if (owner is not null) dialog.Owner = owner;

        TextBox box = new()
        {
            Text = text,
            AcceptsReturn = multiline,
            AcceptsTab = false,
            TextWrapping = TextWrapping.Wrap,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalContentAlignment = VerticalAlignment.Top,
            FontFamily = new FontFamily("Cascadia Mono, Consolas"),
            FontSize = 13,
            Background = EditorBack,
            Foreground = TextBrush,
            CaretBrush = TextBrush,
            SelectionBrush = Accent,
            BorderBrush = GridLine,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(5, 4, 5, 4),
        };
        if (LongBoxTemplate is not null) box.Template = LongBoxTemplate;

        TextBlock title = new() { TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 0, 6) };
        title.Inlines.Add(new System.Windows.Documents.Run(label) { FontWeight = FontWeights.SemiBold, Foreground = TextBrush });
        if (name != label) title.Inlines.Add(new System.Windows.Documents.Run("  " + name) { Foreground = Muted });
        title.Inlines.Add(new System.Windows.Documents.Run(multiline ? "    Ctrl+Enter: OK   Esc: Cancel" : "    Enter or Ctrl+Enter: OK   Esc: Cancel") { Foreground = Muted });

        Button ok = new() { Content = "OK", IsDefault = !multiline, MinWidth = 80, Margin = new Thickness(0, 0, 6, 0) };
        Button cancel = new() { Content = "Cancel", IsCancel = true, MinWidth = 80 };
        ok.Click += (_, _) => dialog.DialogResult = true;
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);

        DockPanel root = new() { Margin = new Thickness(12), LastChildFill = true };
        DockPanel.SetDock(title, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(title);
        root.Children.Add(buttons);
        root.Children.Add(box);
        dialog.Content = root;

        dialog.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
            {
                dialog.DialogResult = true;
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                dialog.DialogResult = false;
                e.Handled = true;
            }
        };
        dialog.Loaded += (_, _) =>
        {
            box.Focus();
            box.CaretIndex = box.Text.Length;
        };

        if (dialog.ShowDialog() != true) return null;
        return multiline
            ? box.Text
            : box.Text.Replace("\r\n", " ", StringComparison.Ordinal).Replace('\n', ' ').Replace('\r', ' ');
    }

    /// <summary>Raises the change after the current input has finished: the host rebuilds the panel, which must not happen inside a focus change.</summary>
    private void Raise(SongDocument? target, PanelStamp made, string blockName, string parameter, string text)
    {
        if (target is null) return;
        Write(target, made, () => ParameterChanged?.Invoke(new OwnedPropertyEdit<SongDocument>(target, target.Revision, blockName, parameter, text)));
    }

    /// <summary>
    /// A write of a control of this panel, after the input that made it: only while the song is the one the panel shows. The panel's own write moves its stamp
    /// on, so a second turn before the check of the first has landed is written too; it was dropped as if the song had changed under the panel, and the panel
    /// that the check rebuilt then showed the first value (the owner's report: a knob that is let go jumps back to an earlier value).
    /// </summary>
    /// <param name="target">The song.</param>
    /// <param name="made">The stamp of the panel the control belongs to.</param>
    /// <param name="write">The write.</param>
    private void Write(SongDocument target, PanelStamp made, Action write)
    {
        if (target.Revision != made.Revision) return;   // the song changed under the panel: the panel is rebuilt from it
        Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
        {
            if (target.Revision != made.Revision) return;   // changed meanwhile by someone else (typing, Undo)
            write();
            made.Revision = target.Revision;
        }));
    }

    private void Select(string name)
    {
        selected = name;
        ApplySelection();
    }

    private void ApplySelection()
    {
        foreach (KeyValuePair<string, RowParts> pair in rowParts)
        {
            bool on = pair.Key == selected;
            pair.Value.NameBack.Background = on ? SelectionBack : Back;
            pair.Value.NameText.Foreground = on || pair.Value.Written ? TextBrush : Muted;
        }

        descriptionTitle.Inlines.Clear();
        if (selected is not null && rowParts.TryGetValue(selected, out RowParts? parts))
        {
            descriptionTitle.Inlines.Add(new System.Windows.Documents.Run(DisplayName(parts.Spec)) { FontWeight = FontWeights.Bold, Foreground = TextBrush });
            descriptionTitle.Inlines.Add(new System.Windows.Documents.Run("  " + parts.Spec.Name) { Foreground = Muted });
            string documentation = parts.Spec.Documentation ?? string.Empty;
            string range = parts.Spec.Min is double min && parts.Spec.Max is double max
                ? string.Format(CultureInfo.InvariantCulture, "Range {0} to {1}{2}. ", min, max, string.IsNullOrEmpty(parts.Spec.Unit) ? string.Empty : " " + parts.Spec.Unit)
                : string.Empty;
            descriptionText.Text = documentation + (documentation.Length > 0 ? "\n" : string.Empty) + range + "Default: " + parts.Spec.Default;
        }
        else if (template is not null)
        {
            descriptionTitle.Inlines.Add(new System.Windows.Documents.Run(template.Title) { FontWeight = FontWeights.Bold, Foreground = TextBrush });
            descriptionText.Text = template.Description;
        }
        else
        {
            descriptionText.Text = string.Empty;
        }

        Dispatcher.BeginInvoke(FitDescription, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>
    /// The height of the description pane for text of this height: all of it (the owner saw a description cut off mid-line at the bottom, 2026-12-01), at least
    /// 44 px and at most 40 % of the panel (longer text scrolls).
    /// </summary>
    /// <param name="wanted">The height the description wants, margins included.</param>
    /// <param name="panelHeight">The height of the panel.</param>
    /// <returns>The height of the pane.</returns>
    public static double DescriptionHeight(double wanted, double panelHeight) =>
        Math.Ceiling(Math.Clamp(wanted + 2, 44, Math.Max(80, panelHeight * 0.4)));

    /// <summary>Gets how much of the description is cut off at the bottom of its pane, in device-independent pixels (0 when it all shows; tests).</summary>
    internal double DescriptionCutOff
    {
        get
        {
            FitDescription();
            UpdateLayout();
            return descriptionPanel is null ? 0 : Math.Max(0, descriptionPanel.DesiredSize.Height - descriptionRow.ActualHeight);
        }
    }

    private void FitDescription()
    {
        if (descriptionSized || descriptionPanel is null || descriptionPanel.Parent is not ScrollViewer view || view.ActualWidth <= 0) return;
        descriptionPanel.Measure(new Size(view.ActualWidth, double.PositiveInfinity));
        descriptionRow.Height = new GridLength(DescriptionHeight(descriptionPanel.DesiredSize.Height, ActualHeight));
    }

    /// <summary>The parameter whose editor has the keyboard focus, or null.</summary>
    private string? FocusedParameter()
    {
        if (Keyboard.FocusedElement is not Visual focus) return null;
        foreach (KeyValuePair<string, RowParts> pair in rowParts)
        {
            if (ReferenceEquals(pair.Value.Cell, focus) || pair.Value.Cell.IsAncestorOf(focus)) return pair.Key;
        }

        return null;
    }

    private static TextBox ValueBox(string text, FontWeight weight) => new()
    {
        Text = text,
        FontWeight = weight,
        Background = Back,
        Foreground = TextBrush,
        CaretBrush = TextBrush,
        SelectionBrush = Accent,
        BorderThickness = new Thickness(0),
        Padding = new Thickness(2, 0, 2, 0),
        MinHeight = RowHeight - 1,
        VerticalContentAlignment = VerticalAlignment.Center,
    };

    private static Style ItemStyle()
    {
        Style style = new(typeof(ComboBoxItem));
        style.Setters.Add(new Setter(Control.ForegroundProperty, TextBrush));
        style.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(4, 2, 4, 2)));
        return style;
    }

    private static ControlTemplate? ParseTemplate(string xaml)
    {
        try
        {
            return XamlReader.Parse(StudioTheme.InTheme(xaml)) as ControlTemplate;
        }
        catch (XamlParseException)
        {
            // The control keeps its default template; the panel still works.
            return null;
        }
    }

    private static SolidColorBrush Frozen(byte r, byte g, byte b)
    {
        SolidColorBrush brush = new(StudioTheme.Rgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private static string DisplayName(TemplateParameterSpec p) => string.IsNullOrWhiteSpace(p.Label) ? p.Name : p.Label;

    /// <summary>The category of a parameter, from its kind and unit.</summary>
    private static string Category(TemplateParameterSpec p)
    {
        if (p.Kind is "file" or "sampleset") return "Files";
        if (p.Options is { Count: > 0 }) return "Choices";
        if (p.Kind == "number" && p.Unit is "dB" or "%" or "Hz" or "ms") return "Sound";
        if (p.Kind == "text" || p.Multiline) return "Text";
        return "Other";
    }

    private const string NoVoice = "(default)";

    /// <summary>The decimals a number is written with: none for a whole step; as many as the template's step has.</summary>
    private static int Decimals(string type, TemplateParameterSpec p)
    {
        if (p.Step is double step and > 0 and < 1) return Math.Min(4, step.ToString(CultureInfo.InvariantCulture).Split('.').ElementAtOrDefault(1)?.Length ?? 0);
        return p.Unit == "dB" || Fine.Is(type, p.Name) ? 1 : 0;
    }

    private static bool Automation(string text) => text.Contains('(', StringComparison.Ordinal);

    // the number of a typed text in the unit of the option (1 kHz is 1000 Hz), or the number it starts with
    private static double? Typed(OptionLimits limits, string text) => OptionValues.Judge(limits, text).Number ?? Leading(text);

    private static double? Leading(string? text)
    {
        if (text is null) return null;
        int end = 0;
        string t = text.Trim().Trim('"');
        while (end < t.Length && (char.IsDigit(t[end]) || t[end] is '.' or '-' or '+')) end++;
        return double.TryParse(t[..end], NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : null;
    }

    private static string Format(double v, int decimals) => Math.Round(v, decimals).ToString("0." + new string('#', decimals), CultureInfo.InvariantCulture);

    /// <summary>The parts of one property row that the selection and the focus need.</summary>
    private sealed record RowParts(Border NameBack, TextBlock NameText, FrameworkElement Cell, Control Focus, TemplateParameterSpec Spec, bool Written);
}
