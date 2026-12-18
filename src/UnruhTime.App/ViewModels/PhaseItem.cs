using UnruhTime.Core;

namespace UnruhTime.App.ViewModels;

/// <summary>A phase as shown in the phase selector.</summary>
public sealed record PhaseItem(Phase Phase)
{
    public long Id => Phase.Id;

    public string Display => Phase switch
    {
        { IsDefault: true } => $"{Phase.Name}  (default)",
        { State: PhaseState.Closed } => $"{Phase.Name}  (closed)",
        _ => Phase.Name,
    };
}
