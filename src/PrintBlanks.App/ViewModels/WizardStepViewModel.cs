using System.Windows.Input;

namespace PrintBlanks.App;

/// <summary>One entry in the left step rail: its number, title, and done/active state.</summary>
public sealed class WizardStepViewModel : ViewModelBase
{
    public int Number { get; }
    public string Title { get; }
    public string Hint { get; }
    public ICommand GoCommand { get; }

    public WizardStepViewModel(int number, string title, string hint, ICommand goCommand)
    {
        Number = number;
        Title = title;
        Hint = hint;
        GoCommand = goCommand;
    }

    private bool _isActive;
    public bool IsActive { get => _isActive; private set { if (Set(ref _isActive, value)) OnPropertyChanged(nameof(IsPending)); } }

    private bool _isDone;
    public bool IsDone { get => _isDone; private set { if (Set(ref _isDone, value)) OnPropertyChanged(nameof(IsPending)); } }

    /// <summary>Neither the current step nor a completed one — drawn as a plain numbered bubble.</summary>
    public bool IsPending => !IsActive && !IsDone;

    /// <summary>Recompute done/active against the wizard's current step.</summary>
    public void Refresh(int currentStep)
    {
        IsActive = Number == currentStep;
        IsDone = Number < currentStep;
    }
}
