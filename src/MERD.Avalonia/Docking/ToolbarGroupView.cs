using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;

namespace MERD.Avalonia.Docking;

public sealed class ToolbarGroupView : Border
{
    public static readonly StyledProperty<string> GroupIdProperty =
        AvaloniaProperty.Register<ToolbarGroupView, string>(nameof(GroupId), string.Empty);
    public static readonly StyledProperty<string> TitleProperty =
        AvaloniaProperty.Register<ToolbarGroupView, string>(nameof(Title), string.Empty);

    private Control? _groupContent;
    private Button? _movePrevious;
    private Button? _moveNext;
    private Button? _dragHandle;
    private bool _canMovePrevious;
    private bool _canMoveNext;
    private bool _isReorderingEnabled = true;
    private bool _initialized;

    public string GroupId
    {
        get => GetValue(GroupIdProperty);
        set => SetValue(GroupIdProperty, value);
    }

    public string Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    internal event EventHandler<PointerPressedEventArgs>? DragRequested;
    internal event EventHandler<int>? MoveRequested;

    internal void InitializeChrome()
    {
        if (_initialized) return;
        if (string.IsNullOrWhiteSpace(GroupId))
            throw new InvalidOperationException("A toolbar group requires an identifier.");
        if (string.IsNullOrWhiteSpace(Title))
            throw new InvalidOperationException($"Toolbar group '{GroupId}' requires a title.");
        _initialized = true;
        Classes.Add("toolbar-group");
        _groupContent = Child ?? throw new InvalidOperationException($"Toolbar group '{GroupId}' has no content.");
        Child = null;

        _dragHandle = new Button
        {
            Content = ToolbarPresentationText.DragHandleGlyph,
            Classes = { "toolbar-group-handle" },
            Focusable = true
        };
        AutomationProperties.SetName(_dragHandle, ToolbarPresentationText.ReorderGroup(Title));
        ToolTip.SetTip(_dragHandle, ToolbarPresentationText.DragGroup(Title));
        _dragHandle.PointerPressed += (_, args) => DragRequested?.Invoke(this, args);

        _movePrevious = CreateMoveButton(
            ToolbarPresentationText.PreviousGlyph,
            ToolbarPresentationText.MoveGroupPrevious(Title),
            -1);
        _moveNext = CreateMoveButton(
            ToolbarPresentationText.NextGlyph,
            ToolbarPresentationText.MoveGroupNext(Title),
            1);

        var footer = new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("Auto,*,Auto,Auto"),
            Classes = { "toolbar-group-footer" }
        };
        footer.Children.Add(_dragHandle);
        var label = new TextBlock { Text = Title, Classes = { "toolbar-group-label" } };
        Grid.SetColumn(label, 1);
        footer.Children.Add(label);
        Grid.SetColumn(_movePrevious, 2);
        Grid.SetColumn(_moveNext, 3);
        footer.Children.Add(_movePrevious);
        footer.Children.Add(_moveNext);

        var layout = new StackPanel { Orientation = Orientation.Vertical };
        layout.Children.Add(_groupContent);
        layout.Children.Add(footer);
        Child = layout;
        GotFocus += (_, _) => SetMoveButtonsVisible(true);
        LostFocus += (_, _) => SetMoveButtonsVisible(IsKeyboardFocusWithin);
    }

    internal void ApplyOrientation(Orientation orientation, double availableCrossAxis)
    {
        Classes.Set("vertical", orientation == Orientation.Vertical);
        if (_groupContent is StackPanel stack) stack.Orientation = orientation;
        if (_groupContent is WrapPanel wrap)
        {
            wrap.Orientation = Orientation.Horizontal;
            wrap.MaxWidth = orientation == Orientation.Vertical
                ? Math.Max(availableCrossAxis, 1)
                : double.PositiveInfinity;
        }
    }

    internal void UpdateMoveAvailability(bool canMovePrevious, bool canMoveNext)
    {
        _canMovePrevious = canMovePrevious;
        _canMoveNext = canMoveNext;
        if (_movePrevious is not null) _movePrevious.IsEnabled = _isReorderingEnabled && canMovePrevious;
        if (_moveNext is not null) _moveNext.IsEnabled = _isReorderingEnabled && canMoveNext;
    }

    internal void SetReorderingEnabled(bool enabled)
    {
        _isReorderingEnabled = enabled;
        if (_dragHandle is not null) _dragHandle.IsEnabled = enabled;
        if (_movePrevious is not null) _movePrevious.IsEnabled = enabled && _canMovePrevious;
        if (_moveNext is not null) _moveNext.IsEnabled = enabled && _canMoveNext;
    }

    private Button CreateMoveButton(string content, string accessibleName, int offset)
    {
        var button = new Button
        {
            Content = content,
            Classes = { "toolbar-group-move" },
            Opacity = 0,
            IsHitTestVisible = false
        };
        AutomationProperties.SetName(button, accessibleName);
        ToolTip.SetTip(button, accessibleName);
        button.Click += (_, _) => MoveRequested?.Invoke(this, offset);
        return button;
    }

    private void SetMoveButtonsVisible(bool visible)
    {
        if (_movePrevious is not null)
        {
            _movePrevious.Opacity = visible ? 1 : 0;
            _movePrevious.IsHitTestVisible = visible;
        }
        if (_moveNext is not null)
        {
            _moveNext.Opacity = visible ? 1 : 0;
            _moveNext.IsHitTestVisible = visible;
        }
    }
}
