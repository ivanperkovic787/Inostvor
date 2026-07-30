using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;
using Inostvor.ViewModels.Workspace;

namespace Inostvor.App.Controls;

/// <summary>
/// Desni Workspace panel (ADR-013 rev.2 §6) — TabControl (Pivot) nad otvorenim skupom panela
/// (<see cref="WorkspaceViewModel.Panels"/>). Properties je selection-driven; Validation/Review i
/// budući tabovi dolaze kao dodatni provideri, bez izmjene ove ljuske.
/// </summary>
public sealed partial class WorkspaceView : UserControl
{
    public WorkspaceView()
    {
        ViewModel = App.Services.GetRequiredService<WorkspaceViewModel>();
        InitializeComponent();
    }

    public WorkspaceViewModel ViewModel { get; }
}
