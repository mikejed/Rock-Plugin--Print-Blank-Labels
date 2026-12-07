using PrintBlanks.Core;

namespace PrintBlanks.App;

/// <summary>A single field card: behavior selector (or a disabled "Not supported" state).</summary>
public sealed class FieldStateViewModel : ViewModelBase
{
    private readonly FieldState _state;
    private readonly Action _onChanged;

    public FieldStateViewModel(FieldState state, Action onChanged)
    {
        _state = state;
        _onChanged = onChanged;
    }

    public FieldState Model => _state;
    public string DisplayLabel => _state.DisplayLabel;
    // The card's secondary line: a field-specific note when set, otherwise the field type.
    public string TypeLabel => string.IsNullOrEmpty(_state.Note) ? _state.Type.ToString() : _state.Note;
    public bool IsConfigurable => _state.IsConfigurable;

    public IReadOnlyList<FieldBehavior> Behaviors => _state.Options;

    public FieldBehavior SelectedBehavior
    {
        get => _state.Behavior;
        set
        {
            if (_state.Behavior == value) return;
            _state.Behavior = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsStaticTextEnabled));
            _onChanged();
        }
    }

    public string StaticText
    {
        get => _state.StaticText;
        set
        {
            if (_state.StaticText == value) return;
            _state.StaticText = value;
            OnPropertyChanged();
            _onChanged();   // debounced upstream, so the preview follows typing without hammering Labelary
        }
    }

    public bool IsStaticTextEnabled => IsConfigurable && SelectedBehavior == FieldBehavior.StaticText;
}
