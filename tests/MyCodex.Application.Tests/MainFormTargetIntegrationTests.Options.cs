using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using MyCodex.Application.DTOs;
using MyCodex.Application.Tests.TestSupport;
using MyCodex.Domain.Entities;
using MyCodex.Domain.Enums;
using MyCodex.Infrastructure.Persistence;
using MyCodex.WinForms.Forms;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    public sealed partial class MainFormTargetIntegrationTests
    {
        [TestCase("pending")]
        [TestCase("failed")]
        [TestCase("ready")]
        [TestCase("edited")]
        public void LocalOptionsConfirmOnlySavesLoadedChangesAndPreservesKeyboardFocus(string state)
        {
            using (var fixture = new TargetFormFixture())
            {
                var config = fixture.Config.Load();
                config.VoiceChat = new VoiceChatSettings { Voice = "marin", OutputVolumePercent = 200 };
                config.BrowserControlEnabled = true;
                fixture.Config.Save(config);
                FormTestDriver.SetField(fixture.Form, "_appConfigSnapshot", config);
                FormTestDriver.SetField(fixture.Form, "_connectionStatus",
                    FormTestDriver.InvokeStatic<string>(typeof(MainForm), "GetConnectionStatusConnectedText"));
                var mode = new PendingModeSettingsFile();
                FormTestDriver.SetField(fixture.Form, "_modeSettingsStore", new JsonModeSettingsStore(fixture.Paths, mode));
                var official = new TaskCompletionSource<AppServerConfigSnapshot>();
                var token = CancellationToken.None;
                fixture.Client.Connect = () => Task.CompletedTask;
                fixture.Client.ReadOptions = ct => { token = ct; return official.Task; };
                fixture.Client.OptionsProfiles = ct => Task.FromResult(new AppServerPermissionProfileListResult());
                var menu = FormTestDriver.Field<MenuItem>(fixture.Form, "_optionsMenuItem");
                var ready = state == "ready" || state == "edited";
                Exception error = null;
                OptionsForm form = null;
                fixture.Form.BeginInvoke(new Action(() =>
                {
                    form = System.Windows.Forms.Application.OpenForms.OfType<OptionsForm>().SingleOrDefault();
                    try
                    {
                        Assert.That(form, Is.Not.Null);
                        form.Location = new Point(-2000, -2000);
                        var tabs = FormTestDriver.Field<TabControl>(form, "_tabControl");
                        var theme = FormTestDriver.Field<ComboBox>(form, "_themeComboBox");
                        Assert.That(form.ActiveControl, Is.SameAs(tabs));
                        Assert.That(form.SelectNextControl(tabs, true, true, true, true), Is.True);
                        Assert.That(form.ActiveControl, Is.SameAs(theme));
                        PumpUntil(() => mode.ReadStarted && token.CanBeCanceled);
                        Assert.That(theme.Focused, Is.True, "Shown must not undo an immediate Tab.");
                        var font = FormTestDriver.Field<ComboBox>(form, "_uiFontScaleComboBox");
                        var startup = FormTestDriver.Field<ComboBox>(form, "_startupModeComboBox");
                        Assert.That(startup.Enabled, Is.False);
                        Assert.That(startup.IsHandleCreated, Is.False, "Opening Appearance must not create the hidden Office dropdown.");
                        // A phone updates permissions after this dialog has already read its local options.
                        config.CustomApprovalSettings.CommandPrefixes.Add("git status");
                        fixture.Config.Save(config);
                        font.SelectedIndex = 1;
                        Assert.That(font.Focus(), Is.True);
                        if (ready)
                        {
                            mode.Pending.SetResult(Tuple.Create(true, "{\"DefaultStartupMode\":1,\"OfficeRootPath\":\"C:\\\\Work\"}"));
                            official.SetResult(new AppServerConfigSnapshot());
                            PumpUntil(() => startup.Enabled && form.HasOfficialCodexSettings);
                            Assert.That(startup.SelectedIndex, Is.EqualTo(1));
                            if (state == "edited") startup.SelectedIndex = 0;
                            else
                            {
                                // Startup onboarding can finish after the dialog has read its baseline.
                                FormTestDriver.SetField(fixture.Form, "_activeModeSettings", new ModeSettingsSnapshot());
                                FormTestDriver.SetField(fixture.Form, "_globalServerConfigSnapshot",
                                    new AppServerConfigSnapshot { ServiceTier = "priority" });
                                FormTestDriver.InvokeAndWait(fixture.Form, "PromptForStartupFastModeIfNeededAsync");
                                Assert.That(FormTestDriver.Field<object>(fixture.Form, "_fastModePrompt").ToString(), Is.EqualTo("Deferred"));
                                FormTestDriver.SetField(fixture.Form, "_globalServerConfigSnapshot", new AppServerConfigSnapshot());
                            }
                        }
                        else if (state == "failed")
                        {
                            mode.Pending.SetException(new IOException("offline"));
                            official.SetException(new IOException("offline"));
                            var status = FormTestDriver.Field<Label>(form, "_officeRootStatusLabel");
                            PumpUntil(() => status.Text != OptionsForm.LoadingText);
                            Assert.That(startup.Enabled || form.HasOfficialCodexSettings, Is.False);
                        }
                        Assert.That(font.Focused, Is.True);
                        Assert.That(font.SelectedIndex, Is.EqualTo(1));
                        FormTestDriver.ClickOk(form);
                        Assert.That(form.DialogResult, Is.EqualTo(DialogResult.OK));
                    }
                    catch (Exception ex) { error = ex; }
                    finally { if (form?.DialogResult == DialogResult.None) form.Close(); }
                }));
                ThreadExceptionEventHandler unexpectedError = (sender, args) => error = args.Exception;
                System.Windows.Forms.Application.ThreadException += unexpectedError;
                bool disposedBeforeWriteCompleted;
                try
                {
                    menu.PerformClick();
                    disposedBeforeWriteCompleted = form?.IsDisposed == true;
                    Assert.That(error, Is.Null);
                    Assert.That(token.IsCancellationRequested, Is.True);
                    mode.Pending.TrySetResult(Tuple.Create(false, string.Empty));
                    official.TrySetResult(new AppServerConfigSnapshot());
                    if (state == "edited")
                    {
                        Assert.That(mode.Writes, Has.Count.EqualTo(1));
                        Assert.That(mode.Writes.Single(), Does.Contain("\"DefaultStartupMode\":0").And.Contain("C:\\\\Work"));
                        FormTestDriver.Invoke(fixture.Form, "SettingsMenuItem_Popup", null, EventArgs.Empty);
                        Assert.That(menu.Enabled, Is.False, "Do not reopen with stale remote settings during a write.");
                        Assert.That(PrepareStartupExit(fixture), Is.False, "Do not exit while accepted settings are being written.");
                    }
                    else Assert.That(mode.Writes, Is.Empty);
                }
                finally
                {
                    mode.Save.TrySetResult(true);
                    try
                    {
                        PumpUntil(() => menu.Enabled);
                        System.Windows.Forms.Application.DoEvents();
                    }
                    finally { System.Windows.Forms.Application.ThreadException -= unexpectedError; }
                }
                Assert.That(error, Is.Null);
                Assert.That(disposedBeforeWriteCompleted, Is.True);
                var saved = fixture.Config.Load();
                Assert.That(saved.UiFontScalePercent, Is.EqualTo(125));
                Assert.That(saved.CustomApprovalSettings.CommandPrefixes, Does.Contain("git status"));
                Assert.That(saved.BrowserControlEnabled, Is.True);
                Assert.That(saved.VoiceChat.Voice, Is.EqualTo("marin"));
                Assert.That(saved.VoiceChat.OutputVolumePercent, Is.EqualTo(200));
                Assert.That(fixture.Client.ConnectCalls, Is.EqualTo(1));
                Assert.That(fixture.Client.WrittenEdits, Is.Null);
            }
        }

        [TestCase("enable")]
        [TestCase("disable")]
        [TestCase("cancel")]
        [TestCase("other-window")]
        public void StartupTargetOptionSavesOnlyConfirmedChangesForTheCurrentTarget(string action)
        {
            using (var fixture = new TargetFormFixture(withSshTarget: true))
            {
                var mac = fixture.Catalog.Load().Targets.Single(t => t.Kind == "Ssh");
                if (action == "disable") fixture.Catalog.SetRememberLastTarget(true, mac.Id);
                var mode = new PendingModeSettingsFile();
                FormTestDriver.SetField(fixture.Form, "_modeSettingsStore", new JsonModeSettingsStore(fixture.Paths, mode));
                FormTestDriver.SetField(fixture.Form, "_appServerRecovery", Task.FromResult(false));
                Exception error = null;
                fixture.Form.BeginInvoke(new Action(() =>
                {
                    var form = System.Windows.Forms.Application.OpenForms.OfType<OptionsForm>().SingleOrDefault();
                    try
                    {
                        form.Location = new Point(-2000, -2000);
                        Assert.That(form.Text, Is.EqualTo(OptionsForm.BaseTitle + " - Mac"));
                        var remember = FormTestDriver.Field<CheckBox>(form, "_rememberLastTargetCheckBox");
                        var key = FormTestDriver.Field<TextBox>(form, "_mainWindowHotKeyTextBox");
                        PumpUntil(() => remember.Enabled);
                        Assert.That(remember.Checked, Is.EqualTo(action == "disable"));
                        Assert.That(remember.AccessibleName, Is.Not.Empty);
                        Assert.That(form.SelectNextControl(key, true, true, true, false), Is.True);
                        Assert.That(remember.Focused, Is.True);
                        if (action == "other-window")
                        {
                            fixture.Catalog.SetRememberLastTarget(true, "windows");
                            FormTestDriver.Field<ComboBox>(form, "_uiFontScaleComboBox").SelectedIndex = 1;
                        }
                        else remember.Checked = !remember.Checked;
                        if (action == "cancel") form.Close();
                        else FormTestDriver.ClickOk(form);
                    }
                    catch (Exception ex) { error = ex; }
                    finally { if (form?.DialogResult == DialogResult.None) form.Close(); }
                }));
                var save = FormTestDriver.Invoke<Task>(fixture.Form, "OpenOptionsAsync");
                mode.Pending.TrySetResult(Tuple.Create(false, string.Empty));
                PumpUntil(() => save.IsCompleted);
                save.GetAwaiter().GetResult();
                Assert.That(error, Is.Null);
                var saved = fixture.Catalog.Load();
                Assert.That(saved.RememberLastTarget, Is.EqualTo(action == "enable" || action == "other-window"));
                Assert.That(saved.LastOpenedTargetId, Is.EqualTo(action == "enable" ? mac.Id : "windows"));
            }
        }

        [TestCase(DialogResult.OK)]
        [TestCase(DialogResult.Cancel)]
        [TestCase(DialogResult.None)]
        public void StartupTargetOptionDoesNotSaveAnUnfinishedOrFailedRead(DialogResult closeEarly)
        {
            using (var host = new Panel())
            using (var form = new OptionsForm(new AppConfigSnapshot(), null) { TopLevel = false })
            using (var release = new ManualResetEventSlim())
            {
                host.Controls.Add(form);
                Task loading = null;
                form.LoadTargetSettingsWhenShown(ct => loading = form.LoadStartupTargetAsync(() =>
                {
                    if (closeEarly == DialogResult.None) throw new IOException("catalog unavailable");
                    return release.Wait(TimeSpan.FromSeconds(5));
                }, ct));
                form.Show();
                PumpUntil(() => loading != null);
                var remember = FormTestDriver.Field<CheckBox>(form, "_rememberLastTargetCheckBox");
                Assert.That(remember.Enabled, Is.False);
                Assert.That(form.RememberLastTargetChange, Is.Null);
                if (closeEarly == DialogResult.OK) FormTestDriver.ClickOk(form);
                if (closeEarly == DialogResult.Cancel) form.Close();
                release.Set();
                PumpUntil(() => loading.IsCompleted);
                loading.GetAwaiter().GetResult();
                Assert.That(remember.Enabled, Is.False);
                Assert.That(form.RememberLastTargetChange, Is.Null);
            }
        }

        [Test]
        public void LocalOptionsConfirmRejectsConflictingApprovalEditsWithoutChangingLiveSettings()
        {
            using (var fixture = new TargetFormFixture())
            {
                var config = fixture.Config.Load();
                FormTestDriver.SetField(fixture.Form, "_appConfigSnapshot", config);
                using (var form = new OptionsForm(config, null))
                {
                    var list = FormTestDriver.Field<ListView>(form, "_customPermissionsListView");
                    list.Items[0].Checked = !list.Items[0].Checked;
                    config.CustomApprovalSettings.CommandPrefixes.Add("git status");
                    fixture.Config.Save(config);
                    var before = File.ReadAllBytes(fixture.Paths.GetConfigFilePath());
                    form.ValidateSelection = () => false;
                    FormTestDriver.ClickOk(form);
                    var args = new object[] { form, false, null };
                    Assert.That(FormTestDriver.Invoke<bool>(fixture.Form, "TrySaveOptionsLocalSettings", args), Is.False);
                    Assert.That(args[2] as string, Is.Not.Empty);
                    Assert.That(FormTestDriver.Field<AppConfigSnapshot>(fixture.Form, "_appConfigSnapshot"), Is.SameAs(config));
                    Assert.That(File.ReadAllBytes(fixture.Paths.GetConfigFilePath()), Is.EqualTo(before));
                }
            }
        }

        [Test]
        public void OfficialOptionsWriteUsesReviewedVersionWhenAnotherClientChangedAnUneditedField()
        {
            using (var fixture = new TargetFormFixture())
            {
                FormTestDriver.SetField(fixture.Form, "_connectionStatus",
                    FormTestDriver.InvokeStatic<string>(typeof(MainForm), "GetConnectionStatusConnectedText"));
                fixture.Client.Connect = () => Task.CompletedTask;
                var observed = new AppServerConfigSnapshot();
                observed.Layers.Add(new AppServerConfigLayer { SourceType = "user", Version = "reviewed" });
                var newer = new AppServerConfigSnapshot { ServiceTier = "fast" };
                newer.Layers.Add(new AppServerConfigLayer { SourceType = "user", Version = "newer" });
                fixture.Client.ReadOptions = ct => Task.FromResult(newer);
                Func<AppServerConfigSnapshot, IReadOnlyCollection<AppServerConfigWriteEdit>> edit =
                    snapshot => new[] { AppServerConfigWriteEdit.CreateReplace("model_verbosity", "low") };
                var write = FormTestDriver.Invoke<Task<bool>>(fixture.Form, "TryWriteOfficialCodexSettingsAsync", edit, observed);
                PumpUntil(() => write.IsCompleted);
                Assert.That(write.GetAwaiter().GetResult(), Is.True);
                Assert.That(fixture.Client.WrittenVersion, Is.EqualTo("reviewed"));
                Assert.That(fixture.Client.WrittenEdits.Single().KeyPath, Is.EqualTo("model_verbosity"));
            }
        }

        [Test]
        public void OptionsConnectionCheckOnConnectedTargetStaysOnTheCurrentClient()
        {
            using (var fixture = new TargetFormFixture())
            {
                var config = File.ReadAllBytes(fixture.Paths.GetConfigFilePath());
                FormTestDriver.SetField(fixture.Form, "_connectionStatus",
                    FormTestDriver.InvokeStatic<string>(typeof(MainForm), "GetConnectionStatusConnectedText"));
                fixture.Client.Connect = () => Task.CompletedTask;
                var connected = FormTestDriver.Invoke<Task<bool>>(fixture.Form, "EnsureOptionsConnectionAsync");
                PumpUntil(() => connected.IsCompleted);
                Assert.That(connected.Result, Is.True);
                Assert.That(fixture.Client.ConnectCalls, Is.EqualTo(1));
                Assert.That(fixture.Client.RestartCalls, Is.Zero);
                Assert.That(File.ReadAllBytes(fixture.Paths.GetConfigFilePath()), Is.EqualTo(config));
            }
        }

        [Test]
        public void ReopeningOptionsWaitsForTheSamePendingReconnect()
        {
            using (var fixture = new TargetFormFixture())
            {
                var connect = new TaskCompletionSource<bool>();
                fixture.Client.Connect = () => connect.Task;
                var config = fixture.Config.Load();
                config.CodexRuntimeSource = MyCodex.Shared.Constants.CodexRuntimeSources.RemoteUnixSsh;
                FormTestDriver.SetField(fixture.Form, "_appConfigSnapshot", config);
                var first = FormTestDriver.Invoke<Task<bool>>(fixture.Form, "EnsureOptionsConnectionAsync");
                PumpUntil(() => fixture.Client.ConnectCalls == 1);
                var reopened = FormTestDriver.Invoke<Task<bool>>(fixture.Form, "EnsureOptionsConnectionAsync");
                Assert.That(reopened.IsCompleted, Is.False);
                connect.SetException(new InvalidOperationException("offline"));
                PumpUntil(() => first.IsCompleted && reopened.IsCompleted);
                Assert.That(first.Result || reopened.Result, Is.False);
                Assert.That(fixture.Client.ConnectCalls, Is.EqualTo(1));
                Assert.That(fixture.Client.RestartCalls, Is.Zero);
                Assert.That(fixture.State.SaveCalls, Is.Zero);
                Assert.That(FormTestDriver.Field<Task<bool>>(fixture.Form, "_appServerRecovery"), Is.Null);
            }
        }

        [TestCase(DialogResult.OK)]
        [TestCase(DialogResult.Cancel)]
        [TestCase(DialogResult.None)]
        public void LocalOptionsStayUsableWhileTargetSettingsLoad(DialogResult closeEarly)
        {
            using (var fixture = new TargetFormFixture())
            using (var host = new Panel())
            using (var form = new OptionsForm(new AppConfigSnapshot(), null, null,
                new OfficeDirectoryOptionsContext { ModeSettingsAvailable = false, ModeSettingsError = OptionsForm.LoadingText }))
            {
                form.TopLevel = false;
                host.Controls.Add(form);
                var pending = new TaskCompletionSource<AppServerConfigSnapshot>();
                var token = CancellationToken.None;
                Task loading = null;
                var profiles = 0;
                fixture.Client.ReadOptions = ct => { token = ct; return pending.Task; };
                fixture.Client.OptionsProfiles = ct =>
                {
                    profiles++;
                    return Task.FromResult(new AppServerPermissionProfileListResult());
                };
                form.LoadTargetSettingsWhenShown(ct => loading = form.LoadOfficialSettingsAsync(fixture.Client, fixture.Root, ct));
                Assert.That(loading, Is.Null);
                form.Show();
                PumpUntil(() => loading != null);
                var tabs = FormTestDriver.Field<TabControl>(form, "_tabControl");
                var startup = FormTestDriver.Field<ComboBox>(form, "_startupModeComboBox");
                var local = tabs.TabPages["permissions"];
                tabs.SelectedTab = local;
                var count = tabs.TabCount;
                Assert.That(local.Enabled, Is.True);
                Assert.That(startup.Enabled, Is.False);
                Assert.That(form.BrowserControlEnabled, Is.Null);
                Assert.That(form.HasOfficialCodexSettings, Is.False);

                if (closeEarly != DialogResult.None)
                {
                    if (closeEarly == DialogResult.OK) FormTestDriver.ClickOk(form);
                    else form.Close();
                    Assert.That(token.IsCancellationRequested, Is.True);
                    pending.SetResult(new AppServerConfigSnapshot());
                    PumpUntil(() => loading.IsCompleted);
                    loading.GetAwaiter().GetResult();
                    Assert.That(profiles, Is.Zero);
                    Assert.That(form.HasOfficialCodexSettings || form.ModeSettingsAvailable, Is.False);
                    return;
                }

                form.SetModeSettings(new OfficeDirectoryOptionsContext { ConfiguredRootPath = @"C:\Office" },
                    new ModeSettingsSnapshot { DefaultStartupMode = AppInteractionMode.Office });
                pending.SetResult(new AppServerConfigSnapshot());
                PumpUntil(() => loading.IsCompleted);
                loading.GetAwaiter().GetResult();
                Assert.That(startup.Enabled, Is.True);
                Assert.That(form.HasOfficialCodexSettings, Is.True);
                Assert.That(profiles, Is.EqualTo(1));
                Assert.That(tabs.SelectedTab, Is.SameAs(local));
                Assert.That(tabs.TabCount, Is.EqualTo(count));
                FormTestDriver.ClickOk(form);
                Assert.That(form.OfficeRootPath, Is.EqualTo(@"C:\Office"));
                Assert.That(form.DefaultStartupMode, Is.EqualTo(AppInteractionMode.Office));
            }
        }
    }
}
