using TxSemanticLab.App.Base;

namespace TxSemanticLab.App.Win.Forms;

public sealed class StartupForm : Form
{
    public StartupForm()
    {
        Text = StartupInfo.Title;
        AutoScaleMode = AutoScaleMode.Font;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(640, 280);
        MinimumSize = new Size(480, 240);

        var closeButton = new Button
        {
            Text = "닫기",
            Dock = DockStyle.Bottom,
            Height = 44
        };
        closeButton.Click += (_, _) => Close();

        Controls.Add(new Label
        {
            Text = StartupInfo.Message,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            Padding = new Padding(24)
        });
        Controls.Add(closeButton);
        CancelButton = closeButton;
    }
}
