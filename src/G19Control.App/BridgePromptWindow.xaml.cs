using System.Windows;

namespace G19Control.App;

/// <summary>
/// Non-modal first-start question for the portable ZIP. G19Control stays fully usable while it
/// is open; declining never touches the registry and the answer is remembered permanently.
/// </summary>
public partial class BridgePromptWindow : Window
{
    private readonly Action<bool> _onDecided;
    private bool _decided;

    public BridgePromptWindow(Action<bool> onDecided)
    {
        InitializeComponent();
        _onDecided = onDecided;
        Owner = Application.Current.MainWindow;
    }

    private void OnYes(object sender, RoutedEventArgs e) => Decide(enabled: true);

    private void OnNo(object sender, RoutedEventArgs e) => Decide(enabled: false);

    private void Decide(bool enabled)
    {
        if (_decided)
            return;
        _decided = true;
        _onDecided(enabled);
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        // Closing with the title-bar X is a decline: no registry change, no repeated question.
        // Call the callback directly - Decide() would call Close() again while we are closing.
        if (!_decided)
        {
            _decided = true;
            _onDecided(false);
        }
        base.OnClosed(e);
    }
}
