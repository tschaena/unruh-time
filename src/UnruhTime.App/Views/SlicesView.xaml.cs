using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using UnruhTime.App.ViewModels;

namespace UnruhTime.App.Views;

/// <summary>Picks the card template for slices and gaps.</summary>
public sealed class SliceTemplateSelector : DataTemplateSelector
{
    public DataTemplate? SliceTemplate { get; set; }

    public DataTemplate? GapTemplate { get; set; }

    public override DataTemplate? SelectTemplate(object item, DependencyObject container)
        => item is SliceRow { IsGap: true } ? GapTemplate : SliceTemplate;
}

/// <summary>The day tab and the time slices tab: heading, figures, timeline (day only) and slice cards.</summary>
public partial class SlicesView : UserControl
{
    private bool _restoring;
    private SlicesViewModel? _viewModel;

    public SlicesView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach(DataContext as SlicesViewModel);
        Timeline.SegmentClicked += (_, id) => _viewModel?.SelectSlice(id);
    }

    private void Attach(SlicesViewModel? viewModel)
    {
        if (_viewModel is not null)
        {
            _viewModel.SelectionRestore -= Restore;
        }

        _viewModel = viewModel;
        if (_viewModel is not null)
        {
            _viewModel.SelectionRestore += Restore;
        }
    }

    private void Restore(object? sender, IReadOnlyList<SliceRow> rows)
    {
        _restoring = true;
        try
        {
            List.SelectedItems.Clear();
            foreach (var row in rows)
            {
                List.SelectedItems.Add(row);
            }

            if (rows.Count > 0)
            {
                List.ScrollIntoView(rows[0]);
            }
        }
        finally
        {
            _restoring = false;
        }

        _viewModel?.SetSelection(List.SelectedItems.Cast<SliceRow>().ToList());
    }

    private void List_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_restoring)
        {
            _viewModel?.SetSelection(List.SelectedItems.Cast<SliceRow>().ToList());
        }
    }

    private void Item_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBoxItem { DataContext: SliceRow row } && _viewModel is not null)
        {
            _viewModel.SetSelection([row]);
            _viewModel.EditCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void List_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_viewModel is null)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Enter:
                _viewModel.EditCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Delete:
                _viewModel.DeleteCommand.Execute(null);
                e.Handled = true;
                break;
        }
    }
}
