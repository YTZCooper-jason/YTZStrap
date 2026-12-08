namespace RobloxAccountManager;

// NOTE: This file must be inside the project folder next to Form1.cs (same namespace),
// otherwise Form1.cs and Program.cs report CS0246 for 'PasswordDialog'.

/// <summary>
/// A small password prompt, built in code so it needs no designer file.
/// With confirm = false it asks for one password (startup and verification).
/// With confirm = true it asks for a new password twice and checks length and match.
/// Constructor: PasswordDialog(title, prompt, confirm, dark), the same call used by Form1.cs
/// and Program.cs. Read PasswordText (or Password) after ShowDialog returns DialogResult.OK.
/// </summary>
public sealed class PasswordDialog : Form
{
    private readonly TextBox _txtPassword = new();
    private readonly TextBox _txtConfirm = new();
    private readonly bool _confirm;

    /// <summary>
    /// The password the user typed. Only meaningful after the dialog returns DialogResult.OK.
    /// </summary>
    public string PasswordText => _txtPassword.Text;

    /// <summary>
    /// Same value as PasswordText, kept so existing code that reads .Password still compiles.
    /// </summary>
    public string Password => _txtPassword.Text;

    public PasswordDialog(string title, string prompt, bool confirm = false, bool dark = false)
    {
        _confirm = confirm;

        Text = title;
        AutoScaleMode = AutoScaleMode.Font;
        AutoScaleDimensions = new SizeF(7F, 15F);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(380, confirm ? 214 : 156);

        var lblPrompt = new Label
        {
            AutoSize = false,
            Location = new Point(16, 14),
            Size = new Size(348, 44),
            Text = prompt
        };

        _txtPassword.Location = new Point(16, 64);
        _txtPassword.Size = new Size(348, 23);
        _txtPassword.UseSystemPasswordChar = true;
        _txtPassword.TabIndex = 0;

        Controls.Add(lblPrompt);
        Controls.Add(_txtPassword);

        int buttonTop = 108;

        Label? lblConfirm = null;
        if (confirm)
        {
            lblConfirm = new Label
            {
                AutoSize = true,
                Location = new Point(16, 98),
                Text = "Confirm password"
            };

            _txtConfirm.Location = new Point(16, 118);
            _txtConfirm.Size = new Size(348, 23);
            _txtConfirm.UseSystemPasswordChar = true;
            _txtConfirm.TabIndex = 1;

            Controls.Add(lblConfirm);
            Controls.Add(_txtConfirm);

            buttonTop = 166;
        }

        var btnOk = new Button
        {
            Text = "OK",
            Location = new Point(192, buttonTop),
            Size = new Size(84, 32),
            TabIndex = 2
        };
        btnOk.Click += BtnOk_Click;

        var btnCancel = new Button
        {
            Text = "Cancel",
            Location = new Point(284, buttonTop),
            Size = new Size(80, 32),
            DialogResult = DialogResult.Cancel,
            TabIndex = 3
        };

        Controls.Add(btnOk);
        Controls.Add(btnCancel);

        AcceptButton = btnOk;
        CancelButton = btnCancel;
        ActiveControl = _txtPassword;

        if (dark)
        {
            Color back = ColorTranslator.FromHtml("#1E1E1E");
            Color panel = ColorTranslator.FromHtml("#2D2D30");
            Color button = ColorTranslator.FromHtml("#3E3E42");
            Color text = ColorTranslator.FromHtml("#F0F0F0");
            Color border = Color.FromArgb(0x5A, 0x5A, 0x60);

            BackColor = back;
            ForeColor = text;
            lblPrompt.ForeColor = text;

            if (lblConfirm != null)
            {
                lblConfirm.ForeColor = text;
            }

            foreach (var box in new[] { _txtPassword, _txtConfirm })
            {
                box.BackColor = panel;
                box.ForeColor = text;
                box.BorderStyle = BorderStyle.FixedSingle;
            }

            foreach (var b in new[] { btnOk, btnCancel })
            {
                b.FlatStyle = FlatStyle.Flat;
                b.FlatAppearance.BorderColor = border;
                b.UseVisualStyleBackColor = false;
                b.BackColor = button;
                b.ForeColor = text;
            }
        }
    }

    private void BtnOk_Click(object? sender, EventArgs e)
    {
        if (_txtPassword.Text.Length == 0)
        {
            MessageBox.Show(this, "Please enter a password.", Text,
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _txtPassword.Focus();
            return;
        }

        if (_confirm)
        {
            if (_txtPassword.Text.Length < StorageManager.MinPasswordLength)
            {
                MessageBox.Show(this,
                    $"The password must be at least {StorageManager.MinPasswordLength} characters.", Text,
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _txtPassword.Focus();
                return;
            }

            if (!string.Equals(_txtPassword.Text, _txtConfirm.Text, StringComparison.Ordinal))
            {
                MessageBox.Show(this, "The two passwords do not match.", Text,
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _txtConfirm.Clear();
                _txtConfirm.Focus();
                return;
            }
        }

        DialogResult = DialogResult.OK;
        Close();
    }
}