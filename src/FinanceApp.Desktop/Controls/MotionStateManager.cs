using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FinanceApp.Desktop.Controls;

/// <summary>
/// Visual state manager for the Fa* control templates: state changes keep their transitions only when the
/// motion level is Completo. With Reduzido/Desativado the hover, press and toggle states switch instantly
/// (colours still change; nothing glides).
/// </summary>
public sealed class MotionStateManager : VisualStateManager
{
    protected override bool GoToStateCore(Control control, FrameworkElement templateRoot, string stateName,
        VisualStateGroup group, VisualState state, bool useTransitions) =>
        base.GoToStateCore(control, templateRoot, stateName, group, state, useTransitions && Motion.AnimationsEnabled);
}
