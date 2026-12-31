#if MIGRATION_UI
using System.Diagnostics;
using Praxiom.Services.SqlLiteEncryption;

namespace Praxiom.LicenseGenerator;

internal sealed class MigrationForm : Form
{
    private readonly TextBox source = new();
    private readonly TextBox destination = new();
    private readonly TextBox originalKey = new() { UseSystemPasswordChar = true, MaxLength = 1024 };
    private readonly Button start = new() { Text = "Avvia migrazione", AutoSize = true };
    private readonly Button open = new() { Text = "Apri cartella", AutoSize = true, Visible = false };
    private readonly Label status = new() { AutoSize = true, MaximumSize = new Size(650, 0) };
    private readonly ProgressBar activity = new() { Style = ProgressBarStyle.Marquee, Visible = false, Width = 640 };
    private readonly TextBox log = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
        Visible = false, Width = 640, Height = 105 };
    private readonly TableLayoutPanel fields = new() { AutoSize = true, ColumnCount = 3 };
    private bool busy;

    internal static int Run()
    {
        var thread = new Thread(() =>
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            Application.Run(new MigrationForm());
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return 0;
    }

    private MigrationForm()
    {
        var simulation = Path.GetFileNameWithoutExtension(Environment.ProcessPath) != "PraxiomMigration-PRODUCTION";
        Text = "Praxiom • Migrazione da DottoressaIorio" + (simulation ? " — SIMULAZIONE" : "");
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(720, 580);
        AutoScroll = true;
        var page = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown,
            WrapContents = false, Padding = new Padding(18), AutoScroll = true };
        Controls.Add(page);
        page.Controls.Add(new Label { AutoSize = true, Font = new Font(Font.FontFamily, 15, FontStyle.Bold),
            Text = "Migrazione del database storico" });
        page.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(650, 0), Padding = new Padding(0, 8, 0, 12),
            Text = "Esegui come amministratore con l’utente autorizzato. Chiudi il vecchio programma. " +
                "Usa una copia completa e coerente del database con i relativi file WAL e SHM, se presenti. " +
                "Scegli una nuova cartella locale protetta. I dati installati non verranno modificati." });
        page.Controls.Add(fields);
        void Field(string label, TextBox input, EventHandler? browse = null)
        {
            input.Width = 340;
            input.AccessibleName = label;
            fields.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left });
            fields.Controls.Add(input);
            if (browse == null) return;
            var button = new Button { Text = "Sfoglia…", AccessibleName = "Sfoglia " + label, AutoSize = true };
            button.Click += browse;
            fields.Controls.Add(button);
        }
        string Suggest(string folder) => Path.Combine(folder, "Praxiom-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        Field("Database originale", source, (_, _) =>
        {
            using var picker = new OpenFileDialog { Filter = "Database (*.db)|*.db", RestoreDirectory = true };
            if (picker.ShowDialog(this) == DialogResult.OK)
            {
                source.Text = picker.FileName;
                if (destination.Text.Length == 0) destination.Text = Suggest(Path.GetDirectoryName(picker.FileName)!);
            }
        });
        Field("Cartella di destinazione", destination, (_, _) =>
        {
            using var picker = new FolderBrowserDialog { Description = "Seleziona la cartella in cui creare la nuova sottocartella" };
            if (picker.ShowDialog(this) == DialogResult.OK) destination.Text = Suggest(picker.SelectedPath);
        });
        Field("EncryptionKey originale", originalKey);
        page.Controls.Add(new Label { Text = "Inserisci la voce EncryptionKey della configurazione originale di DottoressaIorio.",
            AutoSize = true, Padding = new Padding(0, 4, 0, 12) });
        var details = new Button { Text = "Mostra dettagli", AutoSize = true };
        details.Click += (_, _) => { log.Visible = !log.Visible; details.Text = log.Visible ? "Nascondi dettagli" : "Mostra dettagli"; };
        var actions = new FlowLayoutPanel { AutoSize = true };
        actions.Controls.AddRange([start, details, open]);
        page.Controls.AddRange([actions, activity, status, log]);
        start.Click += Migrate;
        open.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo(destination.Text) { UseShellExecute = true }); }
            catch { MessageBox.Show(this, "Impossibile aprire la cartella. Controlla il percorso."); }
        };
        FormClosing += (_, e) => e.Cancel = busy;
    }

    private async void Migrate(object? sender, EventArgs args)
    {
        if (busy) return;
        busy = true;
        fields.Enabled = start.Enabled = false;
        activity.Visible = true;
        log.Clear();
        var input = source.Text.Trim();
        var output = destination.Text.Trim();
        var key = originalKey.Text;
        originalKey.Clear();
        var progress = new Progress<string>(message => log.AppendText(message + Environment.NewLine));
        status.Text = "Verifica della licenza e migrazione in corso…";
        try
        {
            var counts = await Task.Run(() =>
            {
                if (string.IsNullOrWhiteSpace(key)) throw new HistoricalMigration.Failure("Missing key");
                HistoricalMigration.ValidatePaths(input, output,
                    Path.GetDirectoryName(Path.GetDirectoryName(EncryptionKeyResolver.DefaultLocalKeyFilePath))!);
                var customer = InstallerProvisioning.InstalledMigrationPassword();
                SQLitePCL.Batteries_V2.Init();
                return HistoricalMigration.Migrate(input, output, key, customer, progress);
            });
            status.Text = $"Migrazione verificata. Pazienti: {counts.Patients}, terapie: {counts.Therapies}, modelli: {counts.Templates}.\r\n" +
                Path.Combine(output, "app.db") + "\r\nRiapri il programma di installazione, scegli Aggiorna o ripara Praxiom, poi Ripristina da un backup e seleziona il nuovo app.db.";
            destination.Text = output;
            open.Visible = true;
        }
        catch (Exception error)
        {
            status.Text = error switch
            {
                HistoricalMigration.Failure { Message: "Missing key" } => "Inserisci la EncryptionKey originale.",
                HistoricalMigration.Failure { Message: "Historical key incorrect or snapshot damaged." } =>
                    "Verifica la EncryptionKey originale e la completezza della copia.",
                HistoricalMigration.Failure f when f.Message.StartsWith("Duplicate active") =>
                    "Titoli di terapie precompilate duplicati. Contatta il fornitore prima di procedere.",
                UnauthorizedAccessException => "Verifica i permessi di amministratore e di accesso alle cartelle.",
                _ => "Migrazione non completata. Verifica la licenza, i permessi di amministratore, la copia originale e la destinazione locale non ancora esistente."
            };
            fields.Enabled = start.Enabled = true;
        }
        finally { busy = activity.Visible = false; }
    }
}
#endif
