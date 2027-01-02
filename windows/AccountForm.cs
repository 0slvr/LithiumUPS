// Remote access: sign-in and sync state, so the user can see whether readings reach the cloud.
static class AccountSection
{
    public static void Build(Page list)
    {
        list.Heading("Remote access");
        var status = new Label { AutoSize = true, MaximumSize = new Size(520, 0), Margin = new Padding(0, 0, 0, 8) };
        list.Controls.Add(status);
        // Each control is shown only when signed out, except "Sign out".
        var signedOut = new List<Control>();
        Btn? signOut = null;
        void Show()
        {
            var c = CloudSync.Config;
            foreach (var control in signedOut) control.Visible = c.Refresh == "";
            if (signOut != null) signOut.Visible = c.Refresh != "";
            status.Text = c.Refresh == "" ? Loc.T("Not signed in. Sign in to watch from outside home.")
                : Loc.T("Signed in:") + " " + c.Email + "\n" + (CloudSync.Error != "" ? Loc.T(CloudSync.Error)
                : CloudSync.LastSent is DateTime at ? Loc.T("Last sent:") + " " + at.ToLocalTime().ToString("HH:mm:ss")
                : Loc.T("Waiting for the first reading to be sent…"));
        }
        var timer = new System.Windows.Forms.Timer { Interval = 1000 };
        timer.Tick += (_, _) => { if (list.Visible) Show(); };
        list.Disposed += (_, _) => timer.Dispose();
        Show();
        timer.Start();
        var cloud = CloudConfig.Load();
        var email = new TextBox { Text = cloud.Email, PlaceholderText = Loc.T("Email"), Tag = "Email" };
        var password = new TextBox { UseSystemPasswordChar = true, PlaceholderText = Loc.T("Password"), Tag = "Password" };
        // Full-width fields and buttons, as on the phone.
        foreach (var box in new[] { email, password })
        {
            var field = new Field(box) { Height = 44, Margin = new Padding(0, 0, 0, 8) };
            list.Controls.Add(field);
            signedOut.Add(field);
        }
        void Account(string name, Func<Task<string>> run)
        {
            var b = new Btn { Text = name, Tag = "wide", Height = 44, Primary = name is "Sign in" or "Sign in with Google", Margin = new Padding(0, 0, 0, 8) };
            b.Click += async (_, _) =>
            {
                b.Enabled = false;
                var error = await run();
                if (list.IsDisposed) return;
                b.Enabled = true;
                password.Text = "";
                Loc.Show(error == "" ? "Done" : error);
                Show();
            };
            list.Controls.Add(b);
            if (name == "Sign out") signOut = b;
            else signedOut.Add(b);
        }
        Account("Sign in", () => CloudSync.SignIn(email.Text.Trim(), password.Text, false));
        Account("Create account", () => CloudSync.SignIn(email.Text.Trim(), password.Text, true));
        Account("Sign in with Google", async () =>
        {
            using var stop = new CancellationTokenSource();
            list.Disposed += (_, _) => { try { stop.Cancel(); } catch (ObjectDisposedException) { } };
            var error = await CloudSync.SignInGoogle(stop.Token);
            if (error == "" && !list.IsDisposed) email.Text = CloudConfig.Load().Email;
            return error;
        });
        Account("Sign out", () => { CloudSync.SignOut(); email.Text = ""; return Task.FromResult(""); });
        list.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(520, 0), Margin = new Padding(0, 12, 0, 0),
            Text = Loc.T("On the phone, sign in with the same account."),
            Tag = "On the phone, sign in with the same account." });
        Show();
    }
}
