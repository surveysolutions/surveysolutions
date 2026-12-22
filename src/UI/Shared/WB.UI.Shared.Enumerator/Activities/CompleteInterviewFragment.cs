using System.ComponentModel;
using Android.Content.Res;
using Android.Runtime;
using Android.Views;
using AndroidX.Core.Content;
using AndroidX.RecyclerView.Widget;
using AndroidX.ViewPager2.Widget;
using Google.Android.Material.Tabs;
using MvvmCross.DroidX.RecyclerView;
using MvvmCross.Platforms.Android.Binding.BindingContext;
using WB.Core.SharedKernels.Enumerator.ViewModels.InterviewDetails;
using WB.UI.Shared.Enumerator.Converters;
using WB.UI.Shared.Enumerator.CustomControls;

namespace WB.UI.Shared.Enumerator.Activities
{
    [Register("wb.ui.enumerator.activities.interview.CompleteInterviewFragment")]
    public class CompleteInterviewFragment : BaseFragment<CompleteInterviewViewModel>
    {
        protected override int ViewResourceId => Resource.Layout.interview_complete;

        private TabLayout tabLayout;
        private ViewPager2 viewPager;
        private ViewPager2.OnPageChangeCallback pageChangeCallback;
        private TabConfigurationStrategy tabConfigurationStrategy;
        private TabLayoutMediator tabLayoutMediator;
        private int recalculateRequestId;
        private const int RecalculateRetryDelayMs = 50;
        private const int MaxRecalculateAttempts = 10;

        public override View OnCreateView(LayoutInflater inflater, ViewGroup container, Bundle savedInstanceState)
        {
            var view = base.OnCreateView(inflater, container, savedInstanceState);
            tabLayout = view.FindViewById<TabLayout>(Resource.Id.tabLayout);
            viewPager = view.FindViewById<ViewPager2>(Resource.Id.viewPager);
            viewPager.OffscreenPageLimit = 2;
            viewPager.UserInputEnabled = false;
            
            var recyclerView = (RecyclerView)viewPager.GetChildAt(0);
            if (recyclerView != null)
            {
                recyclerView.SetItemAnimator(null);
                recyclerView.OverScrollMode = OverScrollMode.Never;
            }

            SubscribeToViewModel();
            SetupTabsIfNeeded();
            RegisterPageChangeCallback();
            viewPager.Post(RecalculateRecyclerViewHeight);

            return view;
        }

        public override void OnResume()
        {
            base.OnResume();
            if (View == null || IsDetached)
                return;
            SetupTabsIfNeeded();
        }

        public override void OnDestroyView()
        {
            CleanupViewResources();
            base.OnDestroyView();
        }

        private void RegisterPageChangeCallback()
        {
            if (viewPager == null) return;
            pageChangeCallback = new CompleteInterviewPageChangeCallback(this);
            viewPager.RegisterOnPageChangeCallback(pageChangeCallback);
        }

        internal void OnPageChangedFromCallback()
        {
            UpdateTabIndicator();
            RecalculateRecyclerViewHeight();
        }

        public class TabConfigurationStrategy : Java.Lang.Object, TabLayoutMediator.ITabConfigurationStrategy
        {
            private readonly IMvxAndroidBindingContext bindingContext;
            private readonly IList<TabViewModel> tabs;
            private readonly Dictionary<int, PropertyChangedEventHandler> eventHandlers = new();
            private readonly Action onTabSelected;
            private readonly Func<int> getCurrentPosition;
            private TabLayout tabLayout;
            private EventHandler<TabLayout.TabSelectedEventArgs> tabSelectedHandler;

            public TabConfigurationStrategy(
                IMvxAndroidBindingContext bindingContext, 
                IList<TabViewModel> tabs,
                Action onTabSelected,
                Func<int> getCurrentPosition)
            {
                this.bindingContext = bindingContext;
                this.tabs = tabs;
                this.onTabSelected = onTabSelected;
                this.getCurrentPosition = getCurrentPosition;
            }

            public void AttachTabSelectionHandler(TabLayout tabLayout, ViewPager2 viewPager)
            {
                this.tabLayout = tabLayout;

                tabSelectedHandler = (s, e) =>
                {
                    var position = e.Tab.Position;
                    if (!tabs[position].IsEnabled)
                    {
                        viewPager.Post(() => viewPager.SetCurrentItem(getCurrentPosition(), false));
                        return;
                    }
                    onTabSelected?.Invoke();
                };

                tabLayout.TabSelected += tabSelectedHandler;
            }

            public void OnConfigureTab(TabLayout.Tab tab, int position)
            {
                var vm = tabs[position];
                
                var view = bindingContext.BindingInflate(Resource.Layout.interview_complete_tab_item, null);

                var countView = view.FindViewById<TextView>(Resource.Id.tab_count);
                var titleView = view.FindViewById<TextView>(Resource.Id.tab_title);
                var indicator = view.FindViewById<View>(Resource.Id.tab_indicator);

                void SetTabStyles()
                {
                    countView.Text = vm.Count; 
                    titleView.Text = vm.Title; 
                    tab.View.Enabled = vm.IsEnabled;

                    var colorResInt = TabContentToColorConverter.GetColor(vm);
                    var colorInt = ContextCompat.GetColor(tab.View.Context, colorResInt);
                    var color = new Android.Graphics.Color(colorInt);
                    countView?.SetTextColor(color);
                    titleView?.SetTextColor(color);
                    indicator.BackgroundTintList = ColorStateList.ValueOf(color);
                }

                SetTabStyles();

                tab.SetCustomView(view);
                
                // Subscribe to property changes to update tab state dynamically
                PropertyChangedEventHandler handler = (sender, args) =>
                {
                    // Ensure UI updates happen on the main thread
                    tab.View?.Post(() =>
                    {
                        if (string.IsNullOrEmpty(args.PropertyName) || args.PropertyName == nameof(vm.Total))
                            SetTabStyles();
                    });
                };
                
                vm.PropertyChanged += handler;
                eventHandlers[position] = handler;
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    // Unsubscribe from TabSelected event
                    if (tabLayout != null && tabSelectedHandler != null)
                    {
                        tabLayout.TabSelected -= tabSelectedHandler;
                        tabSelectedHandler = null;
                    }

                    // Unsubscribe from property changes
                    foreach (var kvp in eventHandlers)
                    {
                        var position = kvp.Key;
                        var handler = kvp.Value;
                        if (position < tabs.Count)
                        {
                            tabs[position].PropertyChanged -= handler;
                        }
                    }
                    eventHandlers.Clear();
                }

                base.Dispose(disposing);
            }
        }

        private void SetupTabsIfNeeded()
        {
            if (viewPager != null && viewPager.Adapter != null)
                return;

            TrySetupTabs();
        }

        private void SubscribeToViewModel()
        {
            if (observedViewModel == ViewModel)
                return;

            if (observedViewModel != null)
                observedViewModel.PropertyChanged -= ViewModelOnPropertyChanged;

            observedViewModel = ViewModel;
            if (observedViewModel != null)
                observedViewModel.PropertyChanged += ViewModelOnPropertyChanged;
        }

        private void ViewModelOnPropertyChanged(object sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(CompleteInterviewViewModel.Tabs))
            {
                viewPager?.Post(() =>
                {
                    if (View == null || IsDetached || !ReferenceEquals(sender, ViewModel))
                        return;

                    CleanupTabPagerResources();
                    TrySetupTabs();
                    RecalculateRecyclerViewHeight();
                });
            }
            else if (args.PropertyName == nameof(CompleteInterviewViewModel.IsLoading)
                     && sender is CompleteInterviewViewModel viewModel
                     && !viewModel.IsLoading)
            {
                viewPager?.Post(SelectPopulatedTabAfterLoad);
            }
        }

        private void SelectPopulatedTabAfterLoad()
        {
            if (View == null || IsDetached || viewPager == null || ViewModel?.IsLoading != false)
                return;

            var tabs = ViewModel.Tabs;
            if (tabs.Count == 0)
                return;

            var currentItem = viewPager.CurrentItem;
            if (currentItem >= tabs.Count || !tabs[currentItem].IsEnabled)
            {
                var firstEnabledIndex = tabs.FindIndex(tab => tab.IsEnabled);
                if (firstEnabledIndex >= 0)
                    viewPager.SetCurrentItem(firstEnabledIndex, false);
            }

            UpdateTabIndicator();
            RecalculateRecyclerViewHeight();
        }

        private bool TrySetupTabs()
        {
            var currentViewPager = viewPager;
            if (currentViewPager == null)
                return false;

            var tabsViewModels = ViewModel?.Tabs;
            if (tabsViewModels == null)
                return false;
            var adapter = new TabsPagerAdapter(this.Context, this.ChildFragmentManager, this.Lifecycle, tabsViewModels);
            currentViewPager.Adapter = adapter;

            tabConfigurationStrategy = new TabConfigurationStrategy(
                (IMvxAndroidBindingContext)this.BindingContext, 
                tabsViewModels,
                UpdateTabIndicator,
                () => currentViewPager.CurrentItem);
             
            tabLayoutMediator = new TabLayoutMediator(tabLayout, currentViewPager, tabConfigurationStrategy);
            tabLayoutMediator.Attach();
             
            tabConfigurationStrategy.AttachTabSelectionHandler(tabLayout, currentViewPager);
            
            int firstNonEmptyIndex = tabsViewModels.FindIndex(t => t.IsEnabled);
            if (firstNonEmptyIndex > 0)
            {
                currentViewPager.Post(() =>
                {
                    if (View == null || IsDetached)
                        return;
                    if (firstNonEmptyIndex >= tabsViewModels.Count)
                        return;

                    currentViewPager.SetCurrentItem(firstNonEmptyIndex, false);
                    UpdateTabIndicator();
                    RecalculateRecyclerViewHeight();
                });
            }
            else
            {
                UpdateTabIndicator();
            }

            return true;
        }
        
        private void UpdateTabIndicator()
        {
            for (int i = 0; i < tabLayout.TabCount; i++)
            {
                TabLayout.Tab tab = tabLayout.GetTabAt(i);
                var isSelected = tab?.IsSelected ?? false;
                var view = tab?.CustomView;

                if (view == null) continue;

                if (ViewModel != null) tab.View.Enabled = ViewModel.Tabs[i].IsEnabled;

                var indicator = view.FindViewById<View>(Resource.Id.tab_indicator);
                indicator.Visibility = isSelected ? ViewStates.Visible : ViewStates.Invisible;

                view.Selected = isSelected;
            }
        }
        
        private int GetRecyclerContentHeight(MvxRecyclerView recyclerView)
        {
            var computedHeight = recyclerView.ComputeVerticalScrollRange();
            if (computedHeight > 0)
            {
                return computedHeight + recyclerView.PaddingTop + recyclerView.PaddingBottom;
            }

            if (!recyclerView.CanScrollVertically(1) && !recyclerView.CanScrollVertically(-1)
                && recyclerView.MeasuredHeight > 0)
                return recyclerView.MeasuredHeight;

            var width = recyclerView.Width > 0 ? recyclerView.Width : recyclerView.MeasuredWidth;
            if (width <= 0 || recyclerView.GetAdapter()?.ItemCount is not > 0)
                return 0;

            recyclerView.Measure(
                View.MeasureSpec.MakeMeasureSpec(width, MeasureSpecMode.Exactly),
                View.MeasureSpec.MakeMeasureSpec(0, MeasureSpecMode.Unspecified));
            return recyclerView.MeasuredHeight;
        }

        private void RecalculateRecyclerViewHeight()
        {
            int requestId = ++recalculateRequestId;
            RecalculateRecyclerViewHeight(requestId, 0);
        }

        private void RecalculateRecyclerViewHeight(int requestId, int attempt)
        {
            viewPager?.Post(() =>
            {
                if (requestId != recalculateRequestId)
                    return;

                if (View == null || IsDetached || viewPager == null)
                    return;

                int currentItem = viewPager.CurrentItem;
                
                // Get the RecyclerView that ViewPager2 uses internally
                var recyclerView2 = viewPager.GetChildAt(0) as RecyclerView;
                if (recyclerView2 == null) return;
                
                // Find the ViewHolder for the current item
                var viewHolder = recyclerView2.FindViewHolderForAdapterPosition(currentItem);
                if (viewHolder == null)
                {
                    if (attempt < MaxRecalculateAttempts)
                        viewPager.PostDelayed(() => RecalculateRecyclerViewHeight(requestId, attempt + 1), RecalculateRetryDelayMs);
                    return;
                }
                
                var currentView = viewHolder.ItemView;
                var recyclerView = currentView?.FindViewById<MvxRecyclerView>(Resource.Id.recyclerView);
                if (recyclerView == null || recyclerView.Visibility != ViewStates.Visible)
                {
                    if (attempt < MaxRecalculateAttempts)
                        viewPager.PostDelayed(() => RecalculateRecyclerViewHeight(requestId, attempt + 1), RecalculateRetryDelayMs);
                    return;
                }

                if (recyclerView.Width == 0 && recyclerView.MeasuredWidth == 0)
                {
                    if (attempt < MaxRecalculateAttempts)
                        recyclerView.PostDelayed(() => RecalculateRecyclerViewHeight(requestId, attempt + 1), RecalculateRetryDelayMs);
                    return;
                }

                int contentHeight = GetRecyclerContentHeight(recyclerView);
                if (contentHeight == 0)
                {
                    if (attempt < MaxRecalculateAttempts)
                        recyclerView.PostDelayed(() => RecalculateRecyclerViewHeight(requestId, attempt + 1), RecalculateRetryDelayMs);
                    return;
                }
                
                var moreLabel = currentView?.FindViewById<TextView>(Resource.Id.tab_content_more_label);
                int extraHeight = 0;
                if (moreLabel?.Visibility == ViewStates.Visible)
                    extraHeight += GetViewHeight(moreLabel, viewPager);
                
                var rvParams = recyclerView.LayoutParameters;
                rvParams.Height = contentHeight; 
                rvParams.Width = ViewGroup.LayoutParams.MatchParent;
                recyclerView.LayoutParameters = rvParams;
                
                var tabContentLinearLayout = currentView?.FindViewById<LinearLayout>(Resource.Id.tabContentLinearLayout);
                var tabContentPaddings = tabContentLinearLayout.PaddingBottom + tabContentLinearLayout.PaddingTop;

                var vpParams = viewPager.LayoutParameters;
                vpParams.Height = contentHeight + extraHeight + tabContentPaddings; 
                vpParams.Width = ViewGroup.LayoutParams.MatchParent;
                viewPager.LayoutParameters = vpParams;

                viewPager.RequestLayout();
            });
        }
        
        private int GetViewHeight(View view, View parent)
        {
            int parentWidth = parent.MeasuredWidth > 0 ? parent.MeasuredWidth : parent.Width;
            if (parentWidth <= 0)
                parentWidth = ViewGroup.LayoutParams.MatchParent;

            view.Measure(
                View.MeasureSpec.MakeMeasureSpec(parentWidth, MeasureSpecMode.Exactly),
                View.MeasureSpec.MakeMeasureSpec(0, MeasureSpecMode.Unspecified));

            int itemHeight = view.MeasuredHeight;
            if (view.LayoutParameters is ViewGroup.MarginLayoutParams lp)
                itemHeight += lp.TopMargin + lp.BottomMargin;
            return itemHeight;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                CleanupViewResources();
            }
            base.Dispose(disposing);
        }

        private void CleanupViewResources()
        {
            if (observedViewModel != null)
            {
                observedViewModel.PropertyChanged -= ViewModelOnPropertyChanged;
                observedViewModel = null;
            }

            CleanupTabPagerResources();

            if (viewPager != null && pageChangeCallback != null)
            {
                viewPager.UnregisterOnPageChangeCallback(pageChangeCallback);
                pageChangeCallback.Dispose();
                pageChangeCallback = null;
            }
        }

        private void CleanupTabPagerResources()
        {
            if (viewPager != null)
                viewPager.Adapter = null;

            tabLayoutMediator?.Dispose();
            tabLayoutMediator = null;

            tabConfigurationStrategy?.Dispose();
            tabConfigurationStrategy = null;
        }

        private CompleteInterviewViewModel observedViewModel;
    }
}
