using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using ForgeLauncher.ViewModels;

namespace ForgeLauncher.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private ICollectionView? _serversView;

    public MainWindow(MainViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;

        vm.PropertyChanged += OnViewModelPropertyChanged;
        vm.FilterChanged += RefreshServersView;
        AttachServersView();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.Servers)) AttachServersView();
    }

    /// <summary>
    /// The grid shows a filtered, sorted view over the full list. When the list is replaced
    /// (refresh), carry the user's sort over to the new view.
    /// </summary>
    private void AttachServersView()
    {
        var previousSort = _serversView?.SortDescriptions.ToList() ?? new List<SortDescription>();

        var view = CollectionViewSource.GetDefaultView(_vm.Servers);
        view.Filter = o => o is ServerRowViewModel row && _vm.PassesFilter(row);

        using (view.DeferRefresh())
        {
            view.SortDescriptions.Clear();
            if (previousSort.Count == 0)
                previousSort.Add(new SortDescription(nameof(ServerRowViewModel.Players), ListSortDirection.Descending));
            foreach (var sd in previousSort) view.SortDescriptions.Add(sd);
        }

        _serversView = view;
        ServerGrid.ItemsSource = view;
        SyncSortArrows();
        UpdateShownCount();
    }

    private void RefreshServersView()
    {
        if (_serversView is null) return;
        var selected = ServerGrid.SelectedItem;
        _serversView.Refresh();
        if (selected is not null && ServerGrid.Items.Contains(selected))
            ServerGrid.SelectedItem = selected;
        UpdateShownCount();
    }

    private void UpdateShownCount()
    {
        _vm.ShownCount = _serversView is CollectionView cv ? cv.Count : 0;
    }

    private void SyncSortArrows()
    {
        if (_serversView is null) return;
        foreach (var column in ServerGrid.Columns)
        {
            var path = column.SortMemberPath;
            var match = _serversView.SortDescriptions.FirstOrDefault(sd => sd.PropertyName == path);
            column.SortDirection = !string.IsNullOrEmpty(path) && match.PropertyName == path
                ? match.Direction
                : null;
        }
    }

    private void OnGridSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // Only react to the user picking something; list refreshes can briefly clear selection.
        if (e.AddedItems.Count > 0 && e.AddedItems[0] is ServerRowViewModel row)
            _vm.SelectedServer = row;
    }

    private void OnGridDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Ignore double-clicks on headers / scrollbars.
        if (e.OriginalSource is DependencyObject source && FindParent<DataGridRow>(source) is { DataContext: ServerRowViewModel row })
            _vm.JoinCommand.Execute(row);
    }

    private void OnModDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DetailsModList.SelectedItem is ModStatusRow mod)
            _vm.OpenWorkshopCommand.Execute(mod);
    }

    private static T? FindParent<T>(DependencyObject? child) where T : DependencyObject
    {
        while (child is not null)
        {
            if (child is T match) return match;
            child = child is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(child)
                : LogicalTreeHelper.GetParent(child);
        }
        return null;
    }
}
