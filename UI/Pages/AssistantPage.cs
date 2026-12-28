using System.Diagnostics;
using GameLagDoctor.Core;
using GameLagDoctor.Services;

namespace GameLagDoctor.UI;

public sealed partial class MainForm
{
    /// <summary>The last answer, so a language or theme change does not lose it.</summary>
    private string lastAiAnswer = string.Empty;

    private void BuildAssistant(FlowLayoutPanel body)
    {
        var ai = services.Ai;
        if (!ai.HasKey)
        {
            var setup = Card(S.ConnectTheAIAssistant);
            AddParagraph(setup, S.TheAssistantExplainsYourReportsAnd);
            AddParagraph(setup, S.HowToGetTheKeyFive);

            var keyBox = new TextBox
            {
                Width = Math.Max(420, (pageHost?.ClientSize.Width ?? 920) - 200),
                UseSystemPasswordChar = true,
                Font = new Font("Segoe UI", 11),
                BackColor = Dark ? Color.FromArgb(13, 20, 33) : Color.White,
                ForeColor = MainText,
                BorderStyle = BorderStyle.FixedSingle,
                Margin = new Padding(0, 6, 0, 10),
                PlaceholderText = "AIza..."
            };
            AddContent(setup, keyBox);
            var status = new Label { Text = "", AutoSize = true, ForeColor = SecondaryText, Font = new Font("Segoe UI", 10.5f), MaximumSize = new Size(Math.Max(450, (pageHost?.ClientSize.Width ?? 920) - 110), 0), Margin = new Padding(0, 6, 0, 6) };
            var setupRow = ButtonRow();
            setupRow.Controls.Add(Action(S.OpenGoogleAIStudio, () =>
            {
                try { Process.Start(new ProcessStartInfo("https://aistudio.google.com/apikey") { UseShellExecute = true }); }
                catch (Exception ex) { status.Text = ex.Message; }
            }));
            setupRow.Controls.Add(SecondaryAction(S.SaveKey, () =>
            {
                try
                {
                    ai.SaveKey(keyBox.Text);
                    BeginInvoke(new System.Action(() => { DiscardPage("ai"); ShowPage("ai", animate: false); }));
                    SetStatus(S.AIKeySavedOnThisPC);
                }
                catch (Exception ex) { status.Text = ex.Message; }
            }));
            AddContent(setup, setupRow);
            AddContent(setup, status);

            var help = Card(S.IfSomethingGoesWrong);
            AddParagraph(help, S.NoInternetTheAssistantNeedsA);
            body.Controls.Add(setup);
            body.Controls.Add(help);
            return;
        }

        var ask = Card(S.AskAboutYourPC);
        var head = new Label
        {
            Text = Loc.Format(S.KeyOfQuestionsLeftToday, ai.MaskedKey(), ai.RemainingToday(), AiAdvisorService.DailyFreeLimit),
            AutoSize = true,
            ForeColor = SecondaryText,
            Font = new Font("Segoe UI", 10.5f),
            Margin = new Padding(0, 0, 0, 10)
        };
        AddContent(ask, head);
        AddParagraph(ask, S.TheAssistantSeesTheSameNumbers);
        var question = new TextBox
        {
            Multiline = true,
            Height = 78,
            Width = Math.Max(420, (pageHost?.ClientSize.Width ?? 920) - 96),
            Font = new Font("Segoe UI", 11),
            BackColor = Dark ? Color.FromArgb(13, 20, 33) : Color.White,
            ForeColor = MainText,
            BorderStyle = BorderStyle.FixedSingle,
            Margin = new Padding(0, 4, 0, 10),
            PlaceholderText = S.WhyDoesMyGameStutter
        };
        AddContent(ask, question);
        var answer = Report(lastAiAnswer, 320);
        AddContent(ask, answer);

        var askRow = ButtonRow();
        Button analyze = null!;
        Button askButton = null!;
        void RefreshHead() => head.Text = Loc.Format(S.KeyOfQuestionsLeftToday, ai.MaskedKey(), ai.RemainingToday(), AiAdvisorService.DailyFreeLimit);

        async Task RunAsk(string prompt)
        {
            analyze.Enabled = false;
            askButton.Enabled = false;
            answer.Text = S.Thinking;
            UseWaitCursor = true;
            try
            {
                answer.Text = await ai.AskAsync(prompt, CancellationToken.None);
            }
            catch (Exception ex) { answer.Text = ex.Message; }
            finally
            {
                lastAiAnswer = answer.Text;
                analyze.Enabled = true;
                askButton.Enabled = true;
                UseWaitCursor = false;
                RefreshHead();
            }
        }

        analyze = Action(S.AnalyseMyPC, async () => await RunAsk(S.AnalyseThisDeviceAndGiveMe));
        askRow.Controls.Add(analyze);
        askButton = SecondaryAction(S.Ask, async () =>
        {
            if (string.IsNullOrWhiteSpace(question.Text))
            {
                answer.Text = S.TypeAQuestionFirst;
                return;
            }
            await RunAsk(question.Text);
        });
        askRow.Controls.Add(askButton);
        askRow.Controls.Add(SecondaryAction(S.WhatWillBeSent, async () =>
        {
            answer.Text = S.ReadingTheReport;
            try { answer.Text = await Task.Run(ai.BuildContext); }
            catch (Exception ex) { answer.Text = ex.Message; }
        }));
        askRow.Controls.Add(SecondaryAction(S.RemoveKey, () =>
        {
            ai.ClearKey();
            BeginInvoke(new System.Action(() => { DiscardPage("ai"); ShowPage("ai", animate: false); }));
        }));
        AddContent(ask, askRow);
        body.Controls.Add(ask);
    }
}
