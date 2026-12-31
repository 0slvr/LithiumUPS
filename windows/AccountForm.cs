// Sign-in and sync state on one page, so the user can see whether readings reach the cloud.
class AccountForm : Form
{
    public AccountForm()
    {
        Text = Loc.T("Account");
        RightToLeft = Loc.Direction;
        Font = new Font(Loc.Face, 10);
        var list = new Page();
        void Add(string name, Control c, string note = "") => list.Controls.Add(new Row(name, c, note));
        list.Heading("Sync");
        var status = new Label { AutoSize = true, MaximumSize = new Size(520, 0), Margin = new Padding(0, 0, 0, 8), Font = new Font(Loc.Face, 11, FontStyle.Bold) };
        list.Controls.Add(status);
        // Each control is shown only when signed out, except "Sign out".
        var signedOut = new List<Control>();
        Btn? signOut = null;
        void Refresh()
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
        timer.Tick += (_, _) => Refresh();
        Disposed += (_, _) => timer.Dispose();
        Refresh();
        timer.Start();
        list.Heading("Account");
        var cloud = CloudConfig.Load();
        var email = new TextBox { Text = cloud.Email, PlaceholderText = "name@example.com" };
        var password = new TextBox { UseSystemPasswordChar = true };
        Add("Email", new Field(email));
        signedOut.Add(list.Controls[^1]);
        Add("Password", new Field(password), "At least 6 characters.");
        signedOut.Add(list.Controls[^1]);
        void Account(string name, Func<Task<string>> run)
        {
            var b = new Btn { Text = name, Width = 160 };
            b.Click += async (_, _) =>
            {
                b.Enabled = false;
                var error = await run();
                if (IsDisposed) return;
                b.Enabled = true;
                password.Text = "";
                Loc.Show(error == "" ? "Done" : error);
                Refresh();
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
            Disposed += (_, _) => { try { stop.Cancel(); } catch (ObjectDisposedException) { } };
            var error = await CloudSync.SignInGoogle(stop.Token);
            if (error == "" && !IsDisposed) email.Text = CloudConfig.Load().Email;
            return error;
        });
        Account("Sign out", () => { CloudSync.SignOut(); email.Text = ""; return Task.FromResult(""); });
        list.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(520, 0), Margin = new Padding(0, 12, 0, 0),
            Text = Loc.T("On the phone, sign in with the same account.") });
        Refresh();
        Controls.Add(list);
    }
}
