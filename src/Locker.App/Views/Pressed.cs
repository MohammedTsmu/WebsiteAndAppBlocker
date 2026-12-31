using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Locker.App.Views;

// A screen reader changes these controls without a click, and WPF then only changes how they look.
// Here it presses them, so the choice is really made.

sealed class Switch : CheckBox
{
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    sealed class Peer(Switch owner) : CheckBoxAutomationPeer(owner), IToggleProvider
    {
        ToggleState IToggleProvider.ToggleState => owner.IsChecked == true ? ToggleState.On : ToggleState.Off;
        void IToggleProvider.Toggle() { if (!IsEnabled()) throw new ElementNotEnabledException(); owner.OnClick(); }
    }
}

sealed class HourCell : ToggleButton
{
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    sealed class Peer(HourCell owner) : ToggleButtonAutomationPeer(owner), IToggleProvider
    {
        ToggleState IToggleProvider.ToggleState => owner.IsChecked == true ? ToggleState.On : ToggleState.Off;
        void IToggleProvider.Toggle() { if (!IsEnabled()) throw new ElementNotEnabledException(); owner.OnClick(); }
    }
}

sealed class Choice : RadioButton
{
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    sealed class Peer(Choice owner) : RadioButtonAutomationPeer(owner), ISelectionItemProvider
    {
        bool ISelectionItemProvider.IsSelected => owner.IsChecked == true;
        IRawElementProviderSimple? ISelectionItemProvider.SelectionContainer => null;
        void ISelectionItemProvider.Select() { if (!IsEnabled()) throw new ElementNotEnabledException(); owner.OnClick(); }
        void ISelectionItemProvider.AddToSelection() { if (owner.IsChecked != true) throw new InvalidOperationException(); }
        void ISelectionItemProvider.RemoveFromSelection() { if (owner.IsChecked == true) throw new InvalidOperationException(); }
    }
}
