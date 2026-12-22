using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace UnruhTime.App.ViewModels;

/// <summary>What the day navigator (Journal tab, report by day) binds to.</summary>
public interface IDayNavigation : INotifyPropertyChanged
{
    /// <summary>The day shown, for the calendar; setting null is ignored.</summary>
    DateTime? PickedDate { get; set; }

    /// <summary>The day shown in words.</summary>
    string Heading { get; }

    bool IsToday { get; }

    IRelayCommand PreviousDayCommand { get; }

    IRelayCommand NextDayCommand { get; }

    IRelayCommand TodayCommand { get; }
}
