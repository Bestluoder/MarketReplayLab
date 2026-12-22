using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Replay;
using MarketReplayLab.Wpf;
using MarketReplayLab.Wpf.Timing;
using MarketReplayLab.Wpf.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class WpfReplayDashboardTests
    {
        private static readonly DateTimeOffset T =
            new DateTimeOffset(2026, 9, 14, 1, 30, 0, TimeSpan.Zero);
        private const string Header = "TimestampUtc,Symbol,Price,Volume";
        private const string Row0 = "2026-09-14T01:30:00.0000000+00:00,AAPL,10,1";
        private const string Row1 = "2026-09-14T01:30:01.0000000+00:00,2330,20,2";

        [TestMethod]
        public void GivenNewViewModel_WhenConstructed_ThenDefaultsAreIdleAndSourceFactoryIsLazy()
        {
            int factoryCalls = 0;
            var vm = new MainViewModel(path =>
            {
                factoryCalls++;
                return new FakeSource(() => new[] { Tick(T) });
            });
            Assert.AreEqual(0, factoryCalls);
            Assert.IsFalse(vm.HasSession);
            Assert.IsNull(vm.State);
            Assert.IsNull(vm.VirtualTimeUtc);
            Assert.IsNull(vm.Current);
            Assert.AreEqual(0, vm.TotalCount);
            Assert.AreEqual(0, vm.EmittedCount);
            Assert.AreEqual(0, vm.RemainingCount);
            Assert.AreEqual(0, vm.EmittedTicks.Count);
            Assert.AreEqual("00:00:01", vm.ElapsedText);
            Assert.AreEqual("1", vm.SpeedMultiplierText);
            Assert.IsTrue(vm.LoadCommand.CanExecute(null));
            Assert.IsFalse(vm.PlayCommand.CanExecute(null));
            Assert.IsFalse(vm.PauseCommand.CanExecute(null));
            Assert.IsFalse(vm.StepCommand.CanExecute(null));
            Assert.IsFalse(vm.AdvanceCommand.CanExecute(null));
            Assert.IsFalse(vm.ApplySpeedCommand.CanExecute(null));
            Assert.AreEqual("marketDataSourceFactory", Capture<ArgumentNullException>(
                () => new MainViewModel(null)).ParamName);
        }

        [TestMethod]
        public void GivenValidSource_WhenLoadExecuted_ThenReadySessionUsesEmptyOrdersWithoutOutput()
        {
            var source = new FakeSource(() => new[] { Tick(T) });
            int factoryCalls = 0;
            string chosenPath = null;
            var vm = new MainViewModel(path =>
            {
                factoryCalls++;
                chosenPath = path;
                return source;
            });
            vm.CsvPath = "data.csv";
            vm.LoadCommand.Execute(null);
            Assert.AreEqual("data.csv", chosenPath);
            Assert.AreEqual(1, factoryCalls);
            Assert.AreEqual(1, source.LoadCalls);
            Assert.IsTrue(vm.HasSession);
            Assert.AreEqual(ReplayState.Ready, vm.State);
            Assert.AreEqual(T, vm.VirtualTimeUtc);
            Assert.AreEqual(1, vm.TotalCount);
            Assert.AreEqual(0, vm.EmittedCount);
            Assert.AreEqual(1, vm.RemainingCount);
            Assert.IsNull(vm.Current);
            Assert.AreEqual(0, vm.EmittedTicks.Count);
            Assert.IsTrue(vm.PlayCommand.CanExecute(null));
            vm.PlayCommand.Execute(null);
            vm.StepCommand.Execute(null);
            Assert.AreEqual(1, vm.EmittedTicks.Count);
            Assert.AreEqual(ReplayState.Completed, vm.State);
        }

        [TestMethod]
        public void GivenSuccessfulReload_WhenLoadExecutedAgain_ThenNewSourceSessionAndEmptyDisplayReplaceOld()
        {
            int factoryCalls = 0;
            var vm = new MainViewModel(path =>
            {
                factoryCalls++;
                int count = factoryCalls;
                return new FakeSource(() => count == 1
                    ? (IReadOnlyList<MarketTick>)new[] { Tick(T) }
                    : new[] { Tick(T), Tick(T.AddSeconds(1)) });
            });
            vm.LoadCommand.Execute(null);
            vm.PlayCommand.Execute(null);
            vm.StepCommand.Execute(null);
            Assert.AreEqual(1, vm.EmittedTicks.Count);
            vm.LoadCommand.Execute(null);
            Assert.AreEqual(2, factoryCalls);
            Assert.AreEqual(ReplayState.Ready, vm.State);
            Assert.AreEqual(2, vm.TotalCount);
            Assert.AreEqual(0, vm.EmittedCount);
            Assert.AreEqual(2, vm.RemainingCount);
            Assert.IsNull(vm.Current);
            Assert.AreEqual(0, vm.EmittedTicks.Count);
            Assert.IsTrue(vm.PlayCommand.CanExecute(null));
        }

        [TestMethod]
        public void GivenFailedReload_WhenLoadExecuted_ThenOldSessionTicksAndProgressRemain()
        {
            int next = 0;
            var vm = new MainViewModel(path =>
            {
                if (++next == 1) return new FakeSource(() =>
                    new[] { Tick(T), Tick(T.AddSeconds(1)) });
                throw new IOException("test input failure");
            });
            vm.LoadCommand.Execute(null);
            vm.PlayCommand.Execute(null);
            vm.StepCommand.Execute(null);
            MarketTick prior = vm.EmittedTicks[0];
            ReplayState? state = vm.State;
            DateTimeOffset? time = vm.VirtualTimeUtc;
            int emitted = vm.EmittedCount;
            vm.LoadCommand.Execute(null);
            Assert.IsTrue(vm.HasSession);
            Assert.IsFalse(string.IsNullOrWhiteSpace(vm.ErrorMessage));
            Assert.AreEqual(state, vm.State);
            Assert.AreEqual(time, vm.VirtualTimeUtc);
            Assert.AreEqual(emitted, vm.EmittedCount);
            Assert.AreEqual(1, vm.EmittedTicks.Count);
            Assert.AreSame(prior, vm.Current);
            vm.StepCommand.Execute(null);
            Assert.AreEqual(2, vm.EmittedTicks.Count);
            Assert.AreEqual(ReplayState.Completed, vm.State);
            Assert.AreEqual(string.Empty, vm.ErrorMessage);
        }

        [TestMethod]
        public void GivenNullSourceOrInvalidPath_WhenLoadFails_ThenErrorIsShownAndSuccessfulLoadClearsIt()
        {
            int next = 0;
            var vm = new MainViewModel(path => ++next == 1
                ? null
                : new FakeSource(() => new[] { Tick(T) }));
            vm.LoadCommand.Execute(null);
            Assert.IsFalse(string.IsNullOrWhiteSpace(vm.ErrorMessage));
            Assert.IsFalse(vm.HasSession);
            vm.LoadCommand.Execute(null);
            Assert.IsTrue(vm.HasSession);
            Assert.AreEqual(string.Empty, vm.ErrorMessage);
        }

        [TestMethod]
        public void GivenSourceCreationOrSessionConstructionFailure_WhenReloaded_ThenOldReplayRemains()
        {
            int next = 0;
            var vm = new MainViewModel(path =>
            {
                if (++next == 1) return new FakeSource(() =>
                    new[] { Tick(T), Tick(T.AddSeconds(1)) });
                if (next == 2) return new FakeSource(() => null);
                return null;
            });
            vm.LoadCommand.Execute(null);
            vm.PlayCommand.Execute(null);
            vm.StepCommand.Execute(null);
            MarketTick current = vm.Current;
            vm.LoadCommand.Execute(null);
            Assert.IsFalse(string.IsNullOrWhiteSpace(vm.ErrorMessage));
            Assert.AreEqual(ReplayState.Playing, vm.State);
            Assert.AreEqual(1, vm.EmittedCount);
            Assert.AreSame(current, vm.Current);
            Assert.AreEqual(1, vm.EmittedTicks.Count);
            vm.LoadCommand.Execute(null);
            Assert.IsFalse(string.IsNullOrWhiteSpace(vm.ErrorMessage));
            Assert.AreEqual(ReplayState.Playing, vm.State);
            Assert.AreEqual(1, vm.EmittedTicks.Count);
            vm.StepCommand.Execute(null);
            Assert.AreEqual(ReplayState.Completed, vm.State);
            Assert.AreEqual(2, vm.EmittedTicks.Count);
        }

        [TestMethod]
        public void GivenPlayingSession_WhenPlayPauseResumeStep_ThenCanExecuteAndCountsTrackSession()
        {
            var vm = FromTicks(Tick(T), Tick(T.AddSeconds(1)));
            Assert.IsTrue(vm.PlayCommand.CanExecute(null));
            Assert.IsFalse(vm.PauseCommand.CanExecute(null));
            vm.PlayCommand.Execute(null);
            Assert.AreEqual(ReplayState.Playing, vm.State);
            Assert.IsFalse(vm.PlayCommand.CanExecute(null));
            Assert.IsTrue(vm.PauseCommand.CanExecute(null));
            Assert.IsTrue(vm.StepCommand.CanExecute(null));
            vm.PauseCommand.Execute(null);
            Assert.AreEqual(ReplayState.Paused, vm.State);
            Assert.IsFalse(vm.StepCommand.CanExecute(null));
            Assert.IsTrue(vm.PlayCommand.CanExecute(null));
            Assert.AreEqual(1, vm.EmittedCount,
                "Pause must flush the initial due tick before entering Paused.");
            Assert.AreEqual(1, vm.RemainingCount);
            Assert.AreSame(vm.EmittedTicks[0], vm.Current);
            vm.PlayCommand.Execute(null);
            vm.StepCommand.Execute(null);
            Assert.AreEqual(ReplayState.Completed, vm.State);
            Assert.AreEqual(2, vm.EmittedCount);
            Assert.AreEqual(0, vm.RemainingCount);
            Assert.IsFalse(vm.PlayCommand.CanExecute(null));
            Assert.IsFalse(vm.StepCommand.CanExecute(null));
            Assert.IsFalse(vm.AdvanceCommand.CanExecute(null));
            Assert.IsFalse(vm.PauseCommand.CanExecute(null));
            Assert.IsTrue(vm.ApplySpeedCommand.CanExecute(null));
            vm.StepCommand.Execute(null);
            Assert.AreEqual(2, vm.EmittedTicks.Count);
            Assert.AreEqual(string.Empty, vm.ErrorMessage);
        }

        [TestMethod]
        public void GivenEmptySnapshot_WhenPlayed_ThenCompletedHasNoTicksOrVirtualTime()
        {
            var vm = FromTicks();
            Assert.AreEqual(0, vm.TotalCount);
            vm.PlayCommand.Execute(null);
            Assert.AreEqual(ReplayState.Completed, vm.State);
            Assert.IsNull(vm.VirtualTimeUtc);
            Assert.AreEqual(0, vm.EmittedTicks.Count);
            Assert.IsFalse(vm.StepCommand.CanExecute(null));
            Assert.IsFalse(vm.AdvanceCommand.CanExecute(null));
        }

        [TestMethod]
        public void GivenDueAndNotDueTicks_WhenAdvanced_ThenOnlyDueSourceOrderedTicksAreAppended()
        {
            var first = Tick(T);
            var second = Tick(T.AddSeconds(1), "2330");
            var third = Tick(T.AddSeconds(2), "BTC-USD");
            var vm = FromTicks(first, second, third);
            vm.PlayCommand.Execute(null);
            vm.ElapsedText = "00:00:00";
            vm.AdvanceCommand.Execute(null);
            Assert.AreSame(first, vm.EmittedTicks[0]);
            Assert.AreEqual(1, vm.EmittedCount);
            vm.AdvanceCommand.Execute(null);
            Assert.AreEqual(1, vm.EmittedTicks.Count);
            Assert.AreEqual(T, vm.VirtualTimeUtc);
            vm.ElapsedText = "00:00:01";
            vm.AdvanceCommand.Execute(null);
            Assert.AreSame(second, vm.EmittedTicks[1]);
            Assert.AreEqual(T.AddSeconds(1), vm.VirtualTimeUtc);
            vm.AdvanceCommand.Execute(null);
            Assert.AreSame(third, vm.EmittedTicks[2]);
            Assert.AreEqual(ReplayState.Completed, vm.State);
            Assert.AreEqual(T.AddSeconds(2), vm.VirtualTimeUtc);
        }

        [TestMethod]
        public void GivenInvalidOrNegativeElapsed_WhenAdvanceRequested_ThenProgressAndTicksDoNotChange()
        {
            var vm = FromTicks(Tick(T), Tick(T.AddSeconds(1)));
            vm.PlayCommand.Execute(null);
            vm.ElapsedText = "invalid";
            vm.AdvanceCommand.Execute(null);
            Assert.IsFalse(string.IsNullOrWhiteSpace(vm.ErrorMessage));
            Assert.AreEqual(0, vm.EmittedCount);
            Assert.AreEqual(T, vm.VirtualTimeUtc);
            vm.ElapsedText = "-00:00:01";
            vm.AdvanceCommand.Execute(null);
            Assert.IsFalse(string.IsNullOrWhiteSpace(vm.ErrorMessage));
            Assert.AreEqual(0, vm.EmittedCount);
            Assert.AreEqual(0, vm.EmittedTicks.Count);
            Assert.AreEqual(T, vm.VirtualTimeUtc);
        }

        [TestMethod]
        public void GivenInvalidAndPreciseSpeed_WhenApplied_ThenOnlyPositiveInvariantDecimalChangesSession()
        {
            var vm = FromTicks(Tick(T), Tick(T.AddSeconds(2)));
            vm.SpeedMultiplierText = "invalid";
            vm.ApplySpeedCommand.Execute(null);
            Assert.IsFalse(string.IsNullOrWhiteSpace(vm.ErrorMessage));
            vm.SpeedMultiplierText = "0";
            vm.ApplySpeedCommand.Execute(null);
            Assert.IsFalse(string.IsNullOrWhiteSpace(vm.ErrorMessage));
            vm.SpeedMultiplierText = "-1";
            vm.ApplySpeedCommand.Execute(null);
            Assert.IsFalse(string.IsNullOrWhiteSpace(vm.ErrorMessage));
            vm.PlayCommand.Execute(null);
            vm.AdvanceCommand.Execute(null);
            Assert.AreEqual(1, vm.EmittedCount);
            Assert.AreEqual(T.AddSeconds(1), vm.VirtualTimeUtc);
            vm.SpeedMultiplierText = "1.9999999999999999999999999999";
            vm.ApplySpeedCommand.Execute(null);
            Assert.AreEqual(string.Empty, vm.ErrorMessage);
            Assert.AreEqual("1.9999999999999999999999999999", vm.SpeedMultiplierText);
            vm.AdvanceCommand.Execute(null);
            Assert.AreEqual(2, vm.EmittedCount);
            Assert.AreEqual(ReplayState.Completed, vm.State);
        }

        [TestMethod]
        public void GivenStepAdvanceInterleave_WhenExecuted_ThenTicksAreNeitherRepeatedNorSkipped()
        {
            var first = Tick(T);
            var second = Tick(T.AddSeconds(1));
            var third = Tick(T.AddSeconds(2));
            var vm = FromTicks(first, second, third);
            vm.PlayCommand.Execute(null);
            vm.AdvanceCommand.Execute(null);
            vm.StepCommand.Execute(null);
            vm.AdvanceCommand.Execute(null);
            Assert.AreEqual(3, vm.EmittedTicks.Count);
            Assert.AreSame(first, vm.EmittedTicks[0]);
            Assert.AreSame(second, vm.EmittedTicks[1]);
            Assert.AreSame(third, vm.EmittedTicks[2]);
            Assert.AreEqual(3, vm.EmittedCount);
            Assert.AreEqual(ReplayState.Completed, vm.State);
            Assert.AreEqual(T.AddSeconds(2), vm.VirtualTimeUtc);
        }

        [TestMethod]
        public void GivenEqualTimestampAndDuplicateTicks_WhenAdvanced_ThenSourceSequenceRemainsVisible()
        {
            var first = Tick(T);
            var second = Tick(T, "2330");
            var vm = FromTicks(first, first, second);
            vm.PlayCommand.Execute(null);
            vm.ElapsedText = "00:00:00";
            vm.AdvanceCommand.Execute(null);
            Assert.AreEqual(3, vm.EmittedTicks.Count);
            Assert.AreSame(first, vm.EmittedTicks[0]);
            Assert.AreSame(first, vm.EmittedTicks[1]);
            Assert.AreSame(second, vm.EmittedTicks[2]);
            Assert.AreEqual(ReplayState.Completed, vm.State);
        }

        [TestMethod]
        public void GivenExposedTicks_WhenCallerAttemptsMutation_ThenCollectionIsReadOnly()
        {
            var vm = FromTicks(Tick(T));
            var list = vm.EmittedTicks as IList<MarketTick>;
            Assert.IsNotNull(list);
            Assert.IsTrue(list.IsReadOnly);
            Capture<NotSupportedException>(() => list.Add(Tick(T)));
            Capture<NotSupportedException>(() => list.Clear());
            vm.PlayCommand.Execute(null);
            vm.StepCommand.Execute(null);
            Assert.AreEqual(1, vm.EmittedTicks.Count);
            Capture<NotSupportedException>(() => list.RemoveAt(0));
        }

        [TestMethod]
        public void GivenTickAppendFailureAndReload_WhenObserved_ThenCollectionNotifiesOnlyRealChanges()
        {
            int next = 0;
            var vm = new MainViewModel(path =>
            {
                if (++next == 2) throw new IOException("test reload failure");
                return new FakeSource(() => new[] { Tick(T) });
            });
            var actions = new List<NotifyCollectionChangedAction>();
            ((INotifyCollectionChanged)vm.EmittedTicks).CollectionChanged +=
                (sender, args) => actions.Add(args.Action);
            vm.LoadCommand.Execute(null);
            vm.PlayCommand.Execute(null);
            vm.StepCommand.Execute(null);
            CollectionAssert.AreEqual(new[] { NotifyCollectionChangedAction.Add }, actions);
            vm.LoadCommand.Execute(null);
            CollectionAssert.AreEqual(new[] { NotifyCollectionChangedAction.Add }, actions);
            Assert.AreEqual(1, vm.EmittedTicks.Count);
            vm.LoadCommand.Execute(null);
            CollectionAssert.AreEqual(new[] { NotifyCollectionChangedAction.Add,
                NotifyCollectionChangedAction.Reset }, actions);
            Assert.AreEqual(0, vm.EmittedTicks.Count);
            Assert.AreEqual(ReplayState.Ready, vm.State);
        }

        [TestMethod]
        public void GivenStateChanges_WhenCommandsRun_ThenPropertyAndCanExecuteNotificationsFire()
        {
            var vm = new MainViewModel(path => new FakeSource(() => new[] { Tick(T) }));
            var changed = new List<string>();
            int playChanged = 0;
            int stepChanged = 0;
            vm.PropertyChanged += (sender, args) => changed.Add(args.PropertyName);
            vm.PlayCommand.CanExecuteChanged += (sender, args) => playChanged++;
            vm.StepCommand.CanExecuteChanged += (sender, args) => stepChanged++;
            vm.CsvPath = "data.csv";
            vm.LoadCommand.Execute(null);
            vm.PlayCommand.Execute(null);
            vm.StepCommand.Execute(null);
            CollectionAssert.IsSubsetOf(new[] { "CsvPath", "HasSession", "State",
                "VirtualTimeUtc", "TotalCount", "EmittedCount", "RemainingCount", "Current" },
                changed);
            Assert.IsTrue(playChanged >= 3);
            Assert.IsTrue(stepChanged >= 3);
        }

        [TestMethod]
        public void GivenProductionConstructorAndRealCsv_WhenLoadedAndStepped_ThenDashboardShowsActualTicks()
        {
            WithCsv(Header + "\n" + Row0 + "\n" + Row1 + "\n", path =>
            {
                var vm = new MainViewModel();
                Assert.IsFalse(vm.HasSession);
                Assert.IsNull(vm.State);
                vm.CsvPath = path;
                vm.LoadCommand.Execute(null);
                Assert.IsTrue(vm.HasSession);
                Assert.AreEqual(ReplayState.Ready, vm.State);
                Assert.AreEqual(2, vm.TotalCount);
                vm.PlayCommand.Execute(null);
                vm.StepCommand.Execute(null);
                Assert.AreEqual("AAPL", vm.EmittedTicks[0].Symbol);
                vm.AdvanceCommand.Execute(null);
                Assert.AreEqual("2330", vm.EmittedTicks[1].Symbol);
                Assert.AreEqual(20m, vm.EmittedTicks[1].Price);
                Assert.AreEqual(2, vm.EmittedCount);
                Assert.AreEqual(ReplayState.Completed, vm.State);
                Assert.AreEqual(T.AddSeconds(1), vm.VirtualTimeUtc);
                Assert.AreEqual(string.Empty, vm.ErrorMessage);
            });
        }

        [TestMethod]
        public void GivenRealHeaderOnlyMissingAndMalformedCsv_WhenLoaded_ThenLifecycleAndDiagnosticsAreSafe()
        {
            WithCsv(Header + "\n", path =>
            {
                var vm = new MainViewModel();
                vm.CsvPath = " ";
                vm.LoadCommand.Execute(null);
                Assert.IsFalse(vm.HasSession);
                Assert.IsFalse(string.IsNullOrWhiteSpace(vm.ErrorMessage));
                vm.CsvPath = path;
                vm.LoadCommand.Execute(null);
                Assert.AreEqual(0, vm.TotalCount);
                Assert.AreEqual(string.Empty, vm.ErrorMessage);
                vm.PlayCommand.Execute(null);
                Assert.AreEqual(ReplayState.Completed, vm.State);
                File.Delete(path);
                vm.LoadCommand.Execute(null);
                Assert.IsFalse(string.IsNullOrWhiteSpace(vm.ErrorMessage));
                Assert.AreEqual(ReplayState.Completed, vm.State);
                File.WriteAllText(path, Header + "\ninvalid,AAPL,10,1\n",
                    new UTF8Encoding(false, true));
                vm.LoadCommand.Execute(null);
                StringAssert.Contains(vm.ErrorMessage, "2");
                StringAssert.Contains(vm.ErrorMessage, "TimestampUtc");
                Assert.AreEqual(ReplayState.Completed, vm.State);
                Assert.AreEqual(0, vm.EmittedTicks.Count);
            });
        }

        [TestMethod]
        public void GivenForeignCulture_WhenElapsedAndSpeedParsed_ThenInvariantValuesAndCultureRestoreHold()
        {
            CultureInfo original = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
                var vm = FromTicks(Tick(T), Tick(T.AddSeconds(2)));
                vm.SpeedMultiplierText = "1.5";
                vm.ApplySpeedCommand.Execute(null);
                Assert.AreEqual(string.Empty, vm.ErrorMessage);
                vm.PlayCommand.Execute(null);
                vm.ElapsedText = "00:00:01";
                vm.AdvanceCommand.Execute(null);
                Assert.AreEqual(T.AddTicks(15000000), vm.VirtualTimeUtc);
                Assert.AreEqual(1, vm.EmittedCount);
                vm.SpeedMultiplierText = "1,5";
                vm.ApplySpeedCommand.Execute(null);
                Assert.IsFalse(string.IsNullOrWhiteSpace(vm.ErrorMessage));
                vm.AdvanceCommand.Execute(null);
                Assert.AreEqual(ReplayState.Completed, vm.State);
                Assert.AreEqual(T.AddSeconds(2), vm.VirtualTimeUtc);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = original;
            }
            Assert.AreEqual(original, Thread.CurrentThread.CurrentCulture);
        }


        [TestMethod]
        public void GivenWpfProjectMetadata_WhenInspected_ThenLegacyApplicationMetadataIsComplete()
        {
            string repositoryRoot = FindRepositoryRoot();
            string project = File.ReadAllText(Path.Combine(repositoryRoot,
                @"src\MarketReplayLab.Wpf\MarketReplayLab.Wpf.csproj"));
            string app = File.ReadAllText(Path.Combine(repositoryRoot,
                @"src\MarketReplayLab.Wpf\App.xaml"));

            const string commonPropsImport =
                "<Import Project=\"$(MSBuildExtensionsPath)\\$(MSBuildToolsVersion)\\Microsoft.Common.props\"";
            int commonPropsIndex = project.IndexOf(commonPropsImport,
                StringComparison.Ordinal);
            int firstPropertyGroupIndex = project.IndexOf("<PropertyGroup>",
                StringComparison.Ordinal);
            Assert.IsTrue(commonPropsIndex >= 0
                && commonPropsIndex < firstPropertyGroupIndex,
                "The legacy WPF project must import Microsoft.Common.props before its properties "
                + "to follow the standard Visual Studio 2019 project evaluation order.");

            StringAssert.Contains(project, "<OutputType>WinExe</OutputType>");
            StringAssert.Contains(project,
                "{60DC8134-EBA5-43B8-BCC9-BB4BC16C2548};{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}");
            StringAssert.Contains(project, "<ApplicationDefinition Include=\"App.xaml\">");
            StringAssert.Contains(project, "<Page Include=\"MainWindow.xaml\">");
            StringAssert.Contains(project,
                "<ProjectReference Include=\"..\\MarketReplayLab.Core\\MarketReplayLab.Core.csproj\">");
            StringAssert.Contains(project,
                "<ProjectReference Include=\"..\\MarketReplayLab.Infrastructure\\MarketReplayLab.Infrastructure.csproj\">");
            StringAssert.Contains(app, "x:Class=\"MarketReplayLab.Wpf.App\"");
            StringAssert.Contains(app, "StartupUri=\"MainWindow.xaml\"");
        }

        [TestMethod]
        public void GivenSolutionConfigurations_WhenInspected_ThenEveryProjectBuildsForDebugAndRelease()
        {
            string repositoryRoot = FindRepositoryRoot();
            string solution = File.ReadAllText(Path.Combine(repositoryRoot,
                "MarketReplayLab.sln"));
            var expectedProjects = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "{A19C14D6-0EE5-45AC-BE82-4FDE8D18C301}",
                    @"src\MarketReplayLab.Core\MarketReplayLab.Core.csproj" },
                { "{B13B3E85-87B9-43CB-97B7-914679809D8B}",
                    @"src\MarketReplayLab.Infrastructure\MarketReplayLab.Infrastructure.csproj" },
                { "{C668236C-AD99-4DBF-B6A7-4D979FBB4319}",
                    @"src\MarketReplayLab.Wpf\MarketReplayLab.Wpf.csproj" },
                { "{D49A5296-ABCA-4CDF-B9F1-2F97B145A3AE}",
                    @"tests\MarketReplayLab.Tests\MarketReplayLab.Tests.csproj" }
            };
            var projects = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var mappings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (string line in solution.Split(new[] { "\r\n", "\n" },
                StringSplitOptions.None))
            {
                Match project = Regex.Match(line,
                    "^Project\\(\"[^\"]+\"\\) = \"[^\"]+\", \"([^\"]+)\", \"(\\{[^}]+\\})\"$");
                if (project.Success)
                {
                    projects.Add(project.Groups[2].Value, project.Groups[1].Value);
                    continue;
                }

                Match mapping = Regex.Match(line,
                    @"^\s*(\{[^}]+\})\.(Debug|Release)\|Any CPU\.(ActiveCfg|Build\.0)\s*=\s*(.+)\s*$");
                if (mapping.Success)
                {
                    string key = mapping.Groups[1].Value + "." + mapping.Groups[2].Value
                        + "." + mapping.Groups[3].Value;
                    mappings.Add(key, mapping.Groups[4].Value.Trim());
                }
            }

            Assert.AreEqual(4, projects.Count,
                "The solution must contain exactly the four expected Day 6A projects.");
            Assert.AreEqual(16, mappings.Count,
                "Each project must have ActiveCfg and Build.0 mappings for Debug and Release.");

            foreach (KeyValuePair<string, string> project in expectedProjects)
            {
                Assert.IsTrue(projects.ContainsKey(project.Key),
                    "The solution is missing expected project GUID {0}.", project.Key);
                Assert.AreEqual(project.Value, projects[project.Key], true,
                    CultureInfo.InvariantCulture,
                    "The solution project path does not match GUID " + project.Key + ".");
                string projectText = File.ReadAllText(Path.Combine(repositoryRoot,
                    project.Value.Replace('\\', Path.DirectorySeparatorChar)));
                Match projectGuid = Regex.Match(projectText,
                    @"<ProjectGuid>\s*(\{[^}]+\})\s*</ProjectGuid>");
                Assert.IsTrue(projectGuid.Success,
                    "The project file has no ProjectGuid: " + project.Value);
                Assert.AreEqual(project.Key, projectGuid.Groups[1].Value, true,
                    CultureInfo.InvariantCulture,
                    "The project file GUID does not match its solution declaration.");

                var supportedConfigurations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (Match condition in Regex.Matches(projectText,
                    @"<PropertyGroup\s+Condition=""\s*'\$\(Configuration\)\|\$\(Platform\)'\s*==\s*'([^']+)'\s*"""))
                {
                    supportedConfigurations.Add(condition.Groups[1].Value);
                }

                foreach (string configuration in new[] { "Debug", "Release" })
                {
                    string expectedSolutionMapping = configuration + "|Any CPU";
                    string activeKey = project.Key + "." + configuration + ".ActiveCfg";
                    string buildKey = project.Key + "." + configuration + ".Build.0";
                    Assert.IsTrue(mappings.ContainsKey(activeKey),
                        "Missing {0} for {1}.", activeKey, project.Value);
                    Assert.IsTrue(mappings.ContainsKey(buildKey),
                        "Missing {0} for {1}.", buildKey, project.Value);
                    Assert.AreEqual(expectedSolutionMapping, mappings[activeKey],
                        "ActiveCfg must use the Visual Studio solution platform name for {0}.",
                        project.Value);
                    Assert.AreEqual(expectedSolutionMapping, mappings[buildKey],
                        "Build.0 must include {0} in the solution build.", project.Value);

                    string normalizedProjectMapping = mappings[activeKey].Replace(" ", string.Empty);
                    Assert.IsTrue(supportedConfigurations.Contains(normalizedProjectMapping),
                        "The solution mapping must normalize to a configuration/platform "
                        + "declared by " + project.Value + ".");
                }
            }
        }

        private static void AssertTextIsFullyLaidOut(TextBlock text, double tolerance)
        {
            string content = TextOf(text);
            var probe = new TextBlock
            {
                FontFamily = text.FontFamily,
                FontSize = text.FontSize,
                FontStretch = text.FontStretch,
                FontStyle = text.FontStyle,
                FontWeight = text.FontWeight,
                Text = content,
                TextWrapping = text.TextWrapping
            };

            if (text.TextWrapping == TextWrapping.NoWrap)
            {
                probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Assert.IsTrue(text.ActualWidth + tolerance >= probe.DesiredSize.Width,
                    "Current text '{0}' needs {1} DIPs but received {2} DIPs.",
                    content, probe.DesiredSize.Width, text.ActualWidth);
                return;
            }

            probe.Measure(new Size(text.ActualWidth, double.PositiveInfinity));
            Assert.IsTrue(text.ActualHeight + tolerance >= probe.DesiredSize.Height,
                "Wrapped Current text needs height {0} DIPs but received {1} DIPs.",
                probe.DesiredSize.Height, text.ActualHeight);
        }

        private static string TextOf(TextBlock text)
        {
            return new TextRange(text.ContentStart, text.ContentEnd).Text;
        }

        private static string FindRepositoryRoot()
        {
            DirectoryInfo directory = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (directory != null)
            {
                if (File.Exists(Path.Combine(directory.FullName, "MarketReplayLab.sln")))
                    return directory.FullName;
                directory = directory.Parent;
            }

            Assert.Fail("Could not locate the MarketReplayLab repository root from test output.");
            return null;
        }

        private static IEnumerable<T> Descendants<T>(DependencyObject root)
            where T : DependencyObject
        {
            for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(root, index);
                T match = child as T;
                if (match != null) yield return match;
                foreach (T descendant in Descendants<T>(child)) yield return descendant;
            }
        }

        private static void RunOnStaThread(Action action)
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try { action(); }
                catch (Exception exception) { failure = exception; }
            });
            thread.IsBackground = true;
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();

            if (!thread.Join(TimeSpan.FromSeconds(15)))
                Assert.Fail("The WPF layout test did not finish within 15 seconds.");
            if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
        }

        private static MainViewModel FromTicks(params MarketTick[] ticks)
        {
            var vm = new MainViewModel(path => new FakeSource(() => ticks),
                new ManualPulseScheduler(), new ZeroElapsedSource());
            vm.CsvPath = "fake.csv";
            vm.LoadCommand.Execute(null);
            return vm;
        }

        private static MarketTick Tick(DateTimeOffset timestamp, string symbol = "AAPL")
        {
            return new MarketTick(symbol, timestamp, 10m, 1);
        }

        private static TException Capture<TException>(Action action) where TException : Exception
        {
            try { action(); }
            catch (TException failure)
            {
                if (failure.GetType() != typeof(TException))
                    Assert.Fail("Expected exact exception type " + typeof(TException).Name);
                return failure;
            }
            Assert.Fail("Expected " + typeof(TException).Name);
            return null;
        }

        private static void WithCsv(string content, Action<string> check)
        {
            string directory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "DashboardCsv-" + Guid.NewGuid().ToString("N"));
            string path = Path.Combine(directory, "ticks.csv");
            Directory.CreateDirectory(directory);
            try
            {
                File.WriteAllText(path, content, new UTF8Encoding(false, true));
                check(path);
            }
            finally
            {
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
        }

        private sealed class FakeSource : IMarketDataSource
        {
            private readonly Func<IReadOnlyList<MarketTick>> load;
            internal int LoadCalls { get; private set; }
            internal FakeSource(Func<IReadOnlyList<MarketTick>> load) { this.load = load; }
            public IReadOnlyList<MarketTick> Load()
            {
                LoadCalls++;
                return load();
            }
        }

        private sealed class ManualPulseScheduler : IReplayPulseScheduler
        {
            public event EventHandler Pulse { add { } remove { } }
            public bool IsRunning { get; private set; }
            public void Start() { IsRunning = true; }
            public void Stop() { IsRunning = false; }
            public void Dispose() { IsRunning = false; }
        }

        private sealed class ZeroElapsedSource : IMonotonicElapsedSource
        {
            public bool IsRunning { get; private set; }
            public void StartSegment() { IsRunning = true; }
            public TimeSpan TakeElapsedAndRestart() { return TimeSpan.Zero; }
            public TimeSpan StopSegment()
            {
                IsRunning = false;
                return TimeSpan.Zero;
            }
            public void CancelSegment() { IsRunning = false; }
        }
    }
}
