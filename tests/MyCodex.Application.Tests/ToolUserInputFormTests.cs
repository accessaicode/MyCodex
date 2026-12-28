using System;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using MyCodex.Application.DTOs;
using MyCodex.Application.Tests.TestSupport;
using MyCodex.Infrastructure.AppServer;
using MyCodex.WinForms.Controls;
using MyCodex.WinForms.Forms;
using MyCodex.WinForms.Theming;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    public sealed class ToolUserInputFormTests
    {
        [Test]
        [Apartment(ApartmentState.STA)]
        public void McpApproval_FocusesReadablePromptAndRequiresExplicitSubmitForRememberedChoice()
        {
            var request = AppServerInteractionRequestMapper.BuildPendingMcpElicitationRequest(42, "42", McpToolApprovalTests.Request());
            using (var form = new ToolUserInputForm(request.Questions, "MCP Confirmation", request.Content))
            {
                var controls = FormTestDriver.Descendants<Control>(form).ToList();
                var summary = controls.OfType<AccessibleStaticTextControl>().Single();
                var choices = controls.OfType<ComboBox>().Single();
                Assert.That(summary.Text, Is.EqualTo(request.Content));
                Assert.That(summary.AccessibleName, Is.EqualTo(request.Content));
                Assert.That(summary.TabStop, Is.True);
                Assert.That(summary.TabIndex, Is.Zero);
                Assert.That(choices.AccessibleName, Is.EqualTo(request.Questions[0].Question));
                Assert.That(choices.DropDownStyle, Is.EqualTo(ComboBoxStyle.DropDownList));
                Assert.That(form.FormBorderStyle, Is.EqualTo(FormBorderStyle.Sizable));
                Assert.That(form.MinimumSize.Width, Is.GreaterThanOrEqualTo(620));
                Assert.That(controls.Where(c => c is Panel || c is Label).All(c => !c.TabStop), Is.True);
                Assert.That(controls.OfType<Button>().All(c => !string.IsNullOrWhiteSpace(c.AccessibleName)), Is.True);
                form.Show();
                Assert.That(summary.Focused, Is.True);
                form.SelectNextControl(summary, true, true, true, false);
                Assert.That(choices.Focused, Is.True);
                choices.SelectedIndex = 2;
                Assert.That(form.Answers, Is.Null, "Selecting a scope must not submit approval.");
                form.AcceptButton.PerformClick();
                Assert.That(form.Answers[request.Questions[0].Id], Is.EqualTo(new[] { "always" }));
                Assert.That(form.DialogResult, Is.EqualTo(DialogResult.OK));
            }
        }

        [Test]
        [Apartment(ApartmentState.STA)]
        public void SubagentRequest_IsNamedInTitleAndInTheFocusedPrompt()
        {
            var request = AppServerInteractionRequestMapper.BuildPendingMcpElicitationRequest(42, "42", McpToolApprovalTests.Request());
            using (var form = new ToolUserInputForm(request.Questions, "MCP Confirmation", request.Content, "Darwin"))
            {
                var summary = FormTestDriver.Single<AccessibleStaticTextControl>(form);
                Assert.That(form.Text, Does.EndWith(SubAgentDisplayPlanner.BuildRequesterLabel("Darwin")));
                Assert.That(summary.Text, Is.EqualTo(SubAgentDisplayPlanner.WithRequester("Darwin", request.Content)));
                Assert.That(summary.AccessibleName, Is.EqualTo(summary.Text));
            }

            using (var form = new ToolUserInputForm(request.Questions, "MCP Confirmation", request.Content))
            {
                Assert.That(form.Text, Is.EqualTo("MCP Confirmation"));
            }
        }

        [Test]
        [Apartment(ApartmentState.STA)]
        [SetUICulture("zh-CN")]
        public void McpForm_FocusesFullServiceMessageBeforeRequiredDecision()
        {
            var parameters = AppServerJsonValue.DeserializeDictionary(
                "{\"serverName\":\"probe\",\"mode\":\"form\",\"message\":\"Allow access?\\nOnly for this connection.\"," +
                "\"requestedSchema\":{\"type\":\"object\",\"required\":[\"decision\"],\"properties\":{" +
                "\"decision\":{\"type\":\"string\",\"title\":\"Decision\",\"enum\":[\"allow\",\"deny\"]}}}}");
            var request = AppServerInteractionRequestMapper.BuildPendingMcpElicitationRequest(7, "7", parameters);
            Assert.That(request.IsMcpElicitationConfirmation, Is.False);
            Assert.That(request.Questions.Single().IsOptional, Is.False);

            using (var form = new ToolUserInputForm(request.Questions, "MCP", request.Content))
            {
                form.Show();
                var prompt = FormTestDriver.Single<AccessibleStaticTextControl>(form);
                Assert.That(prompt.Text, Does.Contain("probe").And.Contain("Allow access?\nOnly for this connection."));
                Assert.That(prompt.AccessibleName, Is.EqualTo(prompt.Text));
                Assert.That(prompt.AccessibilityObject.Role, Is.EqualTo(AccessibleRole.StaticText));
                Assert.That(prompt.AccessibilityObject.Name, Is.EqualTo(request.Content));
                Assert.That(prompt.Focused, Is.True);

                form.SelectNextControl(prompt, true, true, true, false);
                var decision = FormTestDriver.Single<ComboBox>(form);
                Assert.That(FormTestDriver.Single<Label>(form).Text, Is.EqualTo("Decision（必填）"));
                Assert.That(decision.AccessibilityObject.Name, Is.EqualTo("Decision（必填）"));
                Assert.That(FormTestDriver.Descendants<TextBox>(form).Any(box => box.ReadOnly), Is.False);
                Assert.That(decision.Focused, Is.True);
                Assert.That(decision.Bottom, Is.LessThanOrEqualTo(decision.Parent.ClientSize.Height));
                decision.SelectedIndex = 1;
                form.SelectNextControl(decision, true, true, true, false);
                Assert.That(((Button)form.AcceptButton).Focused, Is.True);
                form.SelectNextControl((Button)form.AcceptButton, true, true, true, false);
                Assert.That(((Button)form.CancelButton).Focused, Is.True);
                Assert.That(form.Answers, Is.Null);
                form.AcceptButton.PerformClick();
                Assert.That(form.Answers["decision"], Is.EqualTo(new[] { "deny" }));
            }
        }

        [Test]
        [Apartment(ApartmentState.STA)]
        [SetUICulture("en-US")]
        public void McpForm_RealDescriptionAndArrayHintShareOneReadableStopBeforeInput()
        {
            var parameters = AppServerJsonValue.DeserializeDictionary(
                "{\"serverName\":\"probe\",\"mode\":\"form\",\"message\":\"Choose tags.\"," +
                "\"requestedSchema\":{\"type\":\"object\",\"required\":[\"tags\"],\"properties\":{" +
                "\"tags\":{\"type\":\"array\",\"description\":\"Pick project tags.\",\"items\":{\"type\":\"string\"}}}}}");
            var request = AppServerInteractionRequestMapper.BuildPendingMcpElicitationRequest(8, "8", parameters);

            using (var form = new ToolUserInputForm(request.Questions, "MCP", request.Content))
            {
                form.Size = form.MinimumSize;
                form.Show();
                var prompt = FormTestDriver.FindControl<AccessibleStaticTextControl>(form, request.Content);
                form.SelectNextControl(prompt, true, true, true, false);
                var details = FormTestDriver.Descendants<AccessibleStaticTextControl>(form).Single(control => control.Focused);
                Assert.That(details.Text, Is.EqualTo("Pick project tags." + Environment.NewLine + "Enter multiple values separated by commas."));
                Assert.That(details.AccessibilityObject.Name, Is.EqualTo(details.Text));
                Assert.That(details.AccessibilityObject.Role, Is.EqualTo(AccessibleRole.StaticText));
                form.SelectNextControl(details, true, true, true, false);
                var input = FormTestDriver.FindControl<TextBox>(form, "tags (required)");
                Assert.That(input.Focused, Is.True);
                Assert.That(input.Top, Is.GreaterThanOrEqualTo(details.Bottom));
            }
        }

        [Test]
        [Apartment(ApartmentState.STA)]
        public void McpForm_LongFieldDescriptionCanBeReadFromTheKeyboard()
        {
            var question = new AppServerToolUserInputQuestion
            {
                Id = "tags",
                Question = "Tags",
                Description = string.Join(Environment.NewLine, Enumerable.Repeat("Details", 70))
            };
            using (var form = new ToolUserInputForm(new[] { question }, "MCP", "Choose tags."))
            {
                form.Size = form.MinimumSize;
                form.Show();
                form.SelectNextControl(form.ActiveControl, true, true, true, false);
                var details = FormTestDriver.FindControl<AccessibleStaticTextControl>(form, question.Description);
                var viewport = (Panel)details.Parent.Parent;
                Assert.That(details.Focused, Is.True);
                Assert.That(viewport.VerticalScroll.Visible, Is.True);
                Assert.That(FormTestDriver.ProcessCmdKey(form, Keys.PageDown), Is.True);
                Assert.That(FormTestDriver.ProcessCmdKey(form, Keys.End), Is.True);
                Assert.That(details.Parent.Top + details.Bottom, Is.EqualTo(viewport.ClientSize.Height));
                Assert.That(FormTestDriver.ProcessCmdKey(form, Keys.Home), Is.True);
                Assert.That(details.Parent.Top + details.Top, Is.Zero);
                Assert.That(form.Answers, Is.Null);
            }
        }

        [Test]
        [Apartment(ApartmentState.STA)]
        public void McpForm_OptionalFieldsAreNotForcedOrPrefilled()
        {
            var parameters = AppServerJsonValue.DeserializeDictionary(
                "{\"threadId\":\"thread-1\",\"serverName\":\"probe\",\"mode\":\"form\",\"message\":\"Details\"," +
                "\"requestedSchema\":{\"type\":\"object\",\"required\":[\"name\"],\"properties\":{" +
                "\"name\":{\"type\":\"string\"},\"note\":{\"type\":\"string\"},\"notify\":{\"type\":\"boolean\"}}}}");
            var request = AppServerInteractionRequestMapper.BuildPendingMcpElicitationRequest(7, "7", parameters);
            Assert.That(request.Questions.Single(q => q.Id == "name").IsOptional, Is.False);
            Assert.That(request.Questions.Single(q => q.Id == "notify").IsOptional, Is.True);

            using (var form = new ToolUserInputForm(request.Questions, "MCP", request.Content))
            {
                form.Show();
                var nameBox = FormTestDriver.FindControl<TextBox>(form, request.Questions.Single(q => q.Id == "name").Question);
                form.SelectNextControl(form.ActiveControl, true, true, true, false);
                Assert.That(nameBox.Focused, Is.True);
                nameBox.Text = "Ada";
                form.SelectNextControl(nameBox, true, true, true, false);
                var note = FormTestDriver.FindControl<TextBox>(form, "note");
                Assert.That(note.Focused, Is.True);
                Assert.That(note.Parent.Top, Is.GreaterThanOrEqualTo(nameBox.Parent.Bottom));
                form.AcceptButton.PerformClick();

                Assert.That(form.DialogResult, Is.EqualTo(DialogResult.OK));
                Assert.That(form.Answers.Keys, Is.EquivalentTo(new[] { "name" }), "Unanswered optional fields must be left out, not filled in.");
            }
        }

        [Test]
        [Apartment(ApartmentState.STA)]
        public void PromptMeasuresAmpersandsAsLiteralText()
        {
            using (var prompt = new AccessibleStaticTextControl())
            {
                prompt.Text = string.Concat(Enumerable.Repeat("R&D && A&B ", 30));
                var bounds = new Size(210, int.MaxValue);
                var expected = TextRenderer.MeasureText(prompt.Text, prompt.Font, bounds,
                    TextFormatFlags.WordBreak | TextFormatFlags.Left | TextFormatFlags.NoPrefix);
                Assert.That(prompt.GetPreferredSize(bounds).Height, Is.EqualTo(expected.Height));
            }
        }

        [TestCase(250)]
        [TestCase(400)]
        [Apartment(ApartmentState.STA)]
        public void Confirmation_LongContentGrowsWithoutCoveringQuestions(int wordCount)
        {
            var content = "Allow the tool to continue? " + string.Join(" ", Enumerable.Repeat("detail", wordCount));
            var questions = new[]
            {
                new AppServerToolUserInputQuestion { Id = "choice", Question = "Continue?" }
            };
            using (var form = new ToolUserInputForm(questions, "MCP Confirmation", content))
            {
                form.Show();
                System.Windows.Forms.Application.DoEvents();
                var summary = FormTestDriver.Single<AccessibleStaticTextControl>(form);
                var viewport = (Panel)summary.Parent;
                var scrollPanel = viewport.Parent.Controls.OfType<Panel>().Single(panel => panel.AutoScroll && panel != viewport);
                var needed = TextRenderer.MeasureText(
                    summary.Text,
                    summary.Font,
                    new Size(summary.Width, int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.Left | TextFormatFlags.NoPrefix).Height;

                Assert.That(needed, Is.GreaterThan(120), "the content must be longer than the old fixed row");
                Assert.That(summary.Height, Is.GreaterThanOrEqualTo(needed));
                Assert.That(viewport.Height, Is.LessThanOrEqualTo(form.ClientSize.Height / 2));
                Assert.That(summary.AccessibilityObject.Name, Is.EqualTo(content));
                Assert.That(scrollPanel.Top, Is.GreaterThanOrEqualTo(viewport.Bottom));
                Assert.That(scrollPanel.Height, Is.GreaterThan(0));
                if (needed > viewport.ClientSize.Height)
                {
                    Assert.That(FormTestDriver.ProcessCmdKey(form, Keys.End), Is.True);
                    Assert.That(summary.Bottom, Is.LessThanOrEqualTo(viewport.ClientSize.Height));
                    Assert.That(FormTestDriver.ProcessCmdKey(form, Keys.Home), Is.True);
                    Assert.That(summary.Top, Is.EqualTo(0));
                }
                form.SelectNextControl(summary, true, true, true, false);
                Assert.That(FormTestDriver.FindControl<TextBox>(form, "Continue?").Focused, Is.True);
                form.Hide();
            }
        }

        [Test]
        [Apartment(ApartmentState.STA)]
        public void CloseAsExternallyResolved_MarksAbortWithoutAnswers()
        {
            using (var form = new ToolUserInputForm(new[]
                   {
                       new AppServerToolUserInputQuestion
                       {
                           Id = "choice",
                           Question = "Continue?"
                       }
                   }))
            {
                form.Show();
                Assert.That(FormTestDriver.FindControl<TextBox>(form, "Continue?").Focused, Is.True);
                form.CloseAsExternallyResolved();

                Assert.That(form.WasExternallyResolved, Is.True);
                Assert.That(form.DialogResult, Is.EqualTo(DialogResult.Abort));
                Assert.That(form.Answers, Is.Null);
            }
        }

        [Test]
        [Apartment(ApartmentState.STA)]
        public void DialogButtons_UseReadableDarkSurfaceInDarkMode()
        {
            var originalMode = UiTheme.CurrentMode;
            try
            {
                UiTheme.SetCurrentModeForTesting(UiThemeMode.Dark);
                using (var form = new ToolUserInputForm(new[]
                       {
                           new AppServerToolUserInputQuestion { Id = "choice", Question = "Continue?" }
                       }))
                {
                    foreach (var button in FormTestDriver.Descendants<Button>(form))
                    {
                        Assert.That(button.ForeColor, Is.EqualTo(UiTheme.TextColor));
                        Assert.That(button.BackColor, Is.EqualTo(UiTheme.CardBackColor));
                        Assert.That(button.FlatStyle, Is.EqualTo(FlatStyle.Flat));
                        Assert.That(button.UseVisualStyleBackColor, Is.False);
                    }
                }
            }
            finally
            {
                UiTheme.SetCurrentModeForTesting(originalMode);
            }
        }
    }
}
