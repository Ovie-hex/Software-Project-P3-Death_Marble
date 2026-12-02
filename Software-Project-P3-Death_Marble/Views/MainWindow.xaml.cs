using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Linq;

namespace Software_Project_P3_Death_Marble.Views
{
    public partial class MainWindow : Window
    {
        private GameSettings? currentSettings;

        private List<int> currentTurnOrder = new();

        public MainWindow()
        {
            InitializeComponent();

            new Data_Manager();
            new Stage_Customizer();
            ShowInitPage();
        }

        // =====================================
        // 시작 화면
        // =====================================

        private void ShowInitPage()
        {
            MainContainer.Children.Clear();

            InitPage page = new InitPage();

            page.StartRequested += (s, e) =>
            {
                ShowSettingPage();
            };

            MainContainer.Children.Add(page);
        }

        // =====================================
        // 설정 화면
        // =====================================

        private void ShowSettingPage()
        {
            MainContainer.Children.Clear();

            SettingPage page = new SettingPage();

            page.BackRequested += (s, e) =>
            {
                ShowInitPage();
            };

            page.StageCreateRequested += (s, e) =>
            {
                ShowStageCustomPage(null);
            };

            page.StageEditRequested += stage =>
            {
                ShowStageCustomPage(stage);
            };

            page.GameStartRequested += (s, settings) =>
            {
                currentSettings = settings;

                currentTurnOrder.Clear();

                StartConfiguredGame();
            };

            MainContainer.Children.Add(page);
        }

        // =====================================
        // 룰렛 화면
        // =====================================

        private void StartConfiguredGame()
        {
            if (currentSettings == null)
                return;

            int playerCount = currentSettings.PlayerCount;
            if (currentSettings.BotCount == playerCount)
            {
                int[] order = Enumerable.Range(1, playerCount).ToArray();
                Random.Shared.Shuffle(order);
                currentTurnOrder = order.ToList();
                ShowMainGame();
            }
            else
            {
                ShowRoulettePage(playerCount);
            }
        }

        private void ShowRoulettePage(int playerCount)
        {
            MainContainer.Children.Clear();

            RoulettePage page =
                new RoulettePage(playerCount, currentSettings?.BotCount ?? 0);

            page.RouletteCompleted += (s, turnOrder) =>
            {
                currentTurnOrder =
                    new List<int>(turnOrder);

                ShowMainGame();
            };

            MainContainer.Children.Add(page);
        }

        // =====================================
        // 메인 게임 화면
        // =====================================

        private void ShowMainGame()
        {
            if (currentSettings == null)
                return;

            MainContainer.Children.Clear();

            MainGame page = new MainGame(
                currentSettings.PlayerCount,
                currentTurnOrder,
                currentSettings.Stage,
                currentSettings.BotCount);

            page.ExitRequested += (s, e) =>
            {
                ShowSettingPage();
            };

            page.GameFinished += (s, winner) =>
            {
                var players=page.ResultPlayers();
                var result=new ResultPage(); result.ShowResult(players,players.FirstOrDefault(p=>p.Id==winner));
                result.ReplayRequested+=(_,_)=>StartConfiguredGame();
                result.MainMenuRequested+=(_,_)=>ShowInitPage();
                MainContainer.Children.Clear(); MainContainer.Children.Add(result);
            };

            MainContainer.Children.Add(page);
        }

        // =====================================
        // 스테이지 제작 화면
        // =====================================

        private void ShowStageCustomPage(StageData? stageToEdit)
        {
            MainContainer.Children.Clear();

            StageCustomPage page =
                new StageCustomPage(stageToEdit);

            page.BackRequested += (s, e) =>
            {
                ShowSettingPage();
            };

            MainContainer.Children.Add(page);
        }
    }
}
