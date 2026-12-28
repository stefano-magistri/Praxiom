#define MyAppName "Praxiom"
#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#define EncryptionKey GetEnv("PRAXIOM_SETUP_KEY")
#if EncryptionKey == ""
  #error EncryptionKey define is required.
#endif

[Setup]
AppId={{A53D1775-E8B2-4E8D-9FB3-52312AA1E7A4}
AppName={#MyAppName}
AppVersion={#AppVersion}
VersionInfoVersion={#AppVersion}
VersionInfoProductVersion={#AppVersion}
AppPublisher=Praxiom
DefaultDirName={commonappdata}\Praxiom
DefaultGroupName={#MyAppName}
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=commandline
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=Output
OutputBaseFilename=PraxiomSetup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
SetupIconFile=..\Praxiom.App\wwwroot\favicon.ico
UninstallDisplayIcon={app}\Praxiom.App.exe

[Languages]
Name: "italian"; MessagesFile: "compiler:Languages\Italian.isl"

[Files]
Source: "..\Praxiom.App\wwwroot\favicon.ico"; DestDir: "{app}"; Flags: ignoreversion
Source: "tmp\Service.7z"; DestDir: "{app}\_setup"; Flags: ignoreversion
Source: "7z.exe"; DestDir: "{app}\_setup"; Flags: ignoreversion
Source: "7z.dll"; DestDir: "{app}\_setup"; Flags: ignoreversion
Source: "install.bat"; DestDir: "{app}\_setup"; Flags: ignoreversion
Source: "uninstall.bat"; DestDir: "{app}\_setup"; Flags: ignoreversion
Source: "backup_script.ps1"; DestDir: "{app}\_setup"; Flags: ignoreversion
Source: "restore_script.ps1"; DestDir: "{app}\_setup"; Flags: ignoreversion
Source: "tmp\LicenseValidator\Praxiom.LicenseGenerator.exe"; DestDir: "{app}\_setup"; DestName: "setup-helper.exe"; Flags: ignoreversion
Source: "tmp\LicenseValidator\Praxiom.LicenseGenerator.exe"; Flags: dontcopy

[Run]
Filename: "{app}\_setup\install.bat"; Parameters: "{code:GetInstallParams}"; Flags: runhidden waituntilterminated; StatusMsg: "Configurazione del servizio Windows in corso..."; BeforeInstall: BeginServiceConfiguration
Filename: "{code:GetConfiguredUrl}"; Description: "Apri l'applicazione al termine dell'installazione"; Flags: postinstall shellexec nowait skipifsilent; Check: ShouldOpenInstalledApplication

[UninstallRun]
Filename: "{app}\_setup\uninstall.bat"; Parameters: "{code:GetUninstallParams}"; Flags: runhidden waituntilterminated skipifdoesntexist; RunOnceId: "DottoressaIorioAppUninstall"

[Icons]
Name: "{group}\Praxiom App"; Filename: "{app}\Praxiom.App.exe"
Name: "{group}\Praxiom Web"; Filename: "{code:GetConfiguredUrl}"; IconFilename: "{app}\favicon.ico"
Name: "{autodesktop}\Praxiom Web"; Filename: "{code:GetConfiguredUrl}"; IconFilename: "{app}\favicon.ico"

[Code]
const
  ExistingInstallUninstallRegKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{A53D1775-E8B2-4E8D-9FB3-52312AA1E7A4}_is1';
  DefaultServiceUrl = 'http://localhost:5000';

var
  LicensePage: TInputFileWizardPage;
  LicenseProgressPage: TOutputMarqueeProgressWizardPage;
  ValidatedLicensePath: string;
  RestoreOptionPage: TInputOptionWizardPage;
  RestoreFilePage: TInputFileWizardPage;
  LicenseRequestNoteLabel: TNewStaticText;
  LicenseMachineIdLabel: TNewStaticText;
  LicenseAllowedUserLabel: TNewStaticText;
  LicenseMachineIdEdit: TNewEdit;
  LicenseAllowedUserEdit: TNewEdit;
  InstallFailed: Boolean;
  InstallFailedMessage: string;

function InitializeSetup(): Boolean; forward;
function GetMachineId(Value: string): string; forward;
function GetAllowedUsername(Value: string): string; forward;

function TryGetExistingUninstaller(var UninstallCommand: string): Boolean; forward;
function TryGetExistingQuietUninstaller(var UninstallCommand: string): Boolean; forward;
function SplitCommandLine(const CommandLine: string; var FileName: string; var Parameters: string): Boolean; forward;
function WaitForExistingInstallRemoval(): Boolean; forward;
function PromptForExistingInstallAction(const UninstallCommand: string): Boolean; forward;
function IsValidServiceUrl(const Url: string): Boolean; forward;
function ExtractPortFromUrl(const Url: string): Integer; forward;
function IsPortInUse(PortValue: Integer): Boolean; forward;
function GetUninstallParams(Value: string): string; forward;
function ShouldRestoreDatabase(): Boolean; forward;
function GetRestoreBackupPath(): string; forward;
function ValidateSelectedLicense(): Boolean; forward;
function ShouldOpenInstalledApplication(): Boolean; forward;
procedure UpdateFinishedPage(); forward;

function InitializeSetup(): Boolean;
var
  ExistingUninstaller: string;
begin
  Result := True;

  if not TryGetExistingUninstaller(ExistingUninstaller) then
    Exit;

  Result := PromptForExistingInstallAction(ExistingUninstaller);
end;

procedure ResetRestoreSelection(Sender: TObject);
begin
  ValidatedLicensePath := '';
  RestoreOptionPage.SelectedValueIndex := 0;
  RestoreFilePage.Values[0] := '';
end;

function HasValidatedLicense(): Boolean;
begin
  Result := (ValidatedLicensePath <> '') and
    (ValidatedLicensePath = Trim(LicensePage.Values[0]));
end;

procedure InitializeWizard;
var
  DomainName: string;
  MachineId: string;
  AllowedUsername: string;
  RowTop: Integer;
  RowSpacing: Integer;
  SectionSpacing: Integer;
  ShiftAmount: Integer;
begin
  // The wizard captures the exact machine/user pair that must match the generated local license.
  DomainName := GetEnv('USERDOMAIN');
  if Trim(DomainName) = '' then
    DomainName := GetEnv('COMPUTERNAME');
  if Trim(DomainName) = '' then
    AllowedUsername := ExpandConstant('{username}')
  else
    AllowedUsername := DomainName + '\' + ExpandConstant('{username}');

  if not RegQueryStringValue(HKLM, 'SOFTWARE\Microsoft\Cryptography', 'MachineGuid', MachineId) then
    MachineId := '';

  LicensePage := CreateInputFilePage(
    wpWelcome,
    'Licenza',
    'Verifica i dati di licenza e seleziona il file ricevuto, se disponibile.',
    'Se non selezioni alcun file, l''applicazione verra installata in modalita di prova.'
  );
  LicensePage.Add('File licenza:', 'File licenza (*.dat)|*.dat|Tutti i file (*.*)|*.*', '.dat');
  LicenseProgressPage := CreateOutputMarqueeProgressPage(
    'Licenza', 'Verifica del file di licenza selezionato.');
  LicenseProgressPage.SetText('Verifica della licenza in corso...', '');

  RowTop := ScaleY(16);
  RowSpacing := ScaleY(10);
  SectionSpacing := ScaleY(18);

  LicenseMachineIdLabel := TNewStaticText.Create(LicensePage);
  LicenseMachineIdLabel.Parent := LicensePage.Surface;
  LicenseMachineIdLabel.Left := LicensePage.PromptLabels[0].Left;
  LicenseMachineIdLabel.Top := RowTop;
  LicenseMachineIdLabel.Caption := 'Machine ID:';

  LicenseMachineIdEdit := TNewEdit.Create(LicensePage);
  LicenseMachineIdEdit.Parent := LicensePage.Surface;
  LicenseMachineIdEdit.Left := LicensePage.Edits[0].Left;
  LicenseMachineIdEdit.Top := LicenseMachineIdLabel.Top + LicenseMachineIdLabel.Height + ScaleY(4);
  LicenseMachineIdEdit.Width := LicensePage.Edits[0].Width;
  LicenseMachineIdEdit.Text := MachineId;
  LicenseMachineIdEdit.ReadOnly := True;

  LicenseAllowedUserLabel := TNewStaticText.Create(LicensePage);
  LicenseAllowedUserLabel.Parent := LicensePage.Surface;
  LicenseAllowedUserLabel.Left := LicensePage.PromptLabels[0].Left;
  LicenseAllowedUserLabel.Top := LicenseMachineIdEdit.Top + LicenseMachineIdEdit.Height + RowSpacing;
  LicenseAllowedUserLabel.Caption := 'Utente Windows autorizzato:';

  LicenseAllowedUserEdit := TNewEdit.Create(LicensePage);
  LicenseAllowedUserEdit.Parent := LicensePage.Surface;
  LicenseAllowedUserEdit.Left := LicensePage.Edits[0].Left;
  LicenseAllowedUserEdit.Top := LicenseAllowedUserLabel.Top + LicenseAllowedUserLabel.Height + ScaleY(4);
  LicenseAllowedUserEdit.Width := LicensePage.Edits[0].Width;
  LicenseAllowedUserEdit.Text := AllowedUsername;
  LicenseAllowedUserEdit.ReadOnly := True;

  LicenseRequestNoteLabel := TNewStaticText.Create(LicensePage);
  LicenseRequestNoteLabel.Parent := LicensePage.Surface;
  LicenseRequestNoteLabel.Left := LicensePage.PromptLabels[0].Left;
  LicenseRequestNoteLabel.Top := LicenseAllowedUserEdit.Top + LicenseAllowedUserEdit.Height + RowSpacing;
  LicenseRequestNoteLabel.Width := LicensePage.SurfaceWidth - LicenseRequestNoteLabel.Left;
  LicenseRequestNoteLabel.Height := ScaleY(42);
  LicenseRequestNoteLabel.Caption :=
    'Invia questi dati al fornitore per ricevere il file di licenza.' + #13#10 +
    'Se non hai ancora il file, puoi continuare in modalita di prova.';
  LicenseRequestNoteLabel.WordWrap := True;

  ShiftAmount :=
    (LicenseRequestNoteLabel.Top + LicenseRequestNoteLabel.Height + SectionSpacing) -
    LicensePage.PromptLabels[0].Top;
  LicensePage.PromptLabels[0].Top := LicensePage.PromptLabels[0].Top + ShiftAmount;
  LicensePage.Edits[0].Top := LicensePage.Edits[0].Top + ShiftAmount;
  LicensePage.Buttons[0].Top := LicensePage.Buttons[0].Top + ShiftAmount;

  RestoreOptionPage := CreateInputOptionPage(
    LicensePage.ID,
    'Ripristino database',
    'Scegli se ripristinare il database da un file di backup esistente.',
    'Seleziona "Si" solo se vuoi sostituire il database corrente.',
    True,
    False
  );
  RestoreOptionPage.Add('No, usa il database esistente se presente');
  RestoreOptionPage.Add('Si, ripristina da un file di backup');
  RestoreOptionPage.SelectedValueIndex := 0;

  RestoreFilePage := CreateInputFilePage(
    RestoreOptionPage.ID,
    'File di ripristino database',
    'Scegli il file di backup del database da ripristinare.',
    'Seleziona il file di backup `.db` che deve sostituire il database installato.'
  );
  RestoreFilePage.Add('Percorso file di backup:', 'Backup database (*.db)|*.db|Tutti i file (*.*)|*.*', '.db');
  LicensePage.Edits[0].OnChange := @ResetRestoreSelection;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;

  if CurPageID = LicensePage.ID then
  begin
    ValidatedLicensePath := '';
    if Trim(GetMachineId('')) = '' then
    begin
      MsgBox('Machine ID non disponibile. Contatta il fornitore del software.', mbError, MB_OK);
      Result := False;
      Exit;
    end;

    if Trim(GetAllowedUsername('')) = '' then
    begin
      MsgBox('Utente Windows non disponibile. Contatta il fornitore del software.', mbError, MB_OK);
      Result := False;
      Exit;
    end;

    if (Trim(LicensePage.Values[0]) <> '') and (not FileExists(Trim(LicensePage.Values[0]))) then
    begin
      ResetRestoreSelection(nil);
      MsgBox('Il file di licenza selezionato non esiste.', mbError, MB_OK);
      Result := False;
      Exit;
    end;

    if Trim(LicensePage.Values[0]) <> '' then
    begin
      Result := ValidateSelectedLicense();
      if Result then
        ValidatedLicensePath := Trim(LicensePage.Values[0])
      else
        ResetRestoreSelection(nil);
    end;
  end;

  if CurPageID = RestoreFilePage.ID then
  begin
    if ShouldRestoreDatabase() and (Trim(GetRestoreBackupPath()) = '') then
    begin
      MsgBox('Il percorso del file di backup e obbligatorio quando il ripristino del database e attivato.', mbError, MB_OK);
      Result := False;
      Exit;
    end;

    if ShouldRestoreDatabase() and (not FileExists(GetRestoreBackupPath())) then
    begin
      MsgBox('Il file di backup selezionato non esiste.', mbError, MB_OK);
      Result := False;
      Exit;
    end;
  end;
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := False;
  if PageID = RestoreOptionPage.ID then
    Result := not HasValidatedLicense()
  else if PageID = RestoreFilePage.ID then
    Result := not ShouldRestoreDatabase();
end;

function SetEnvironmentVariable(Name, Value: string): Boolean;
  external 'SetEnvironmentVariableW@kernel32.dll stdcall setuponly';

function PrepareToInstall(var NeedsRestart: Boolean): string;
var
  Code: Integer;
begin
  Result := 'Impossibile proteggere la chiave del database.';
  ExtractTemporaryFile('Praxiom.LicenseGenerator.exe');
  if not SetEnvironmentVariable('PRAXIOM_SETUP_KEY', '{#EncryptionKey}') then Exit;
  try
    if Exec(ExpandConstant('{tmp}\Praxiom.LicenseGenerator.exe'),
      'write-secret --secret-file ' + AddQuotes(ExpandConstant('{tmp}\protected.json')),
      '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0) then
      Result := '';
  finally
    SetEnvironmentVariable('PRAXIOM_SETUP_KEY', '');
  end;
end;

function GetInstallParams(Value: string): string;
begin
  Result :=
    '--silent --allowed-username ' + AddQuotes(GetAllowedUsername('')) +
    ' --app-url ' + AddQuotes(DefaultServiceUrl);
  if Trim(LicensePage.Values[0]) <> '' then
    Result := Result + ' --license-file ' + AddQuotes(LicensePage.Values[0]);
  Result := Result + ' --protected-secret ' + AddQuotes(ExpandConstant('{tmp}\protected.json'));
  if ShouldRestoreDatabase() then
    Result := Result + ' --skip-auto-db-restore';
end;

function GetConfiguredUrl(Value: string): string;
begin
  Result := DefaultServiceUrl;
end;

function ShouldOpenInstalledApplication(): Boolean;
begin
  Result := not InstallFailed;
end;

function GetMachineId(Value: string): string;
begin
  Result := Trim(LicenseMachineIdEdit.Text);
end;

function GetAllowedUsername(Value: string): string;
begin
  Result := Trim(LicenseAllowedUserEdit.Text);
end;

function ShouldRestoreDatabase(): Boolean;
begin
  // Also gates --skip-auto-db-restore and the post-install PowerShell invocation.
  Result := HasValidatedLicense() and (RestoreOptionPage.SelectedValueIndex = 1);
end;

function GetRestoreBackupPath(): string;
begin
  Result := Trim(RestoreFilePage.Values[0]);
end;

function TryGetExistingUninstaller(var UninstallCommand: string): Boolean;
begin
  Result :=
    RegQueryStringValue(HKLM64, ExistingInstallUninstallRegKey, 'UninstallString', UninstallCommand) or
    RegQueryStringValue(HKLM, ExistingInstallUninstallRegKey, 'UninstallString', UninstallCommand);
  Result := Result and (Trim(UninstallCommand) <> '');
end;

function TryGetExistingQuietUninstaller(var UninstallCommand: string): Boolean;
begin
  Result :=
    RegQueryStringValue(HKLM64, ExistingInstallUninstallRegKey, 'QuietUninstallString', UninstallCommand) or
    RegQueryStringValue(HKLM, ExistingInstallUninstallRegKey, 'QuietUninstallString', UninstallCommand);
  Result := Result and (Trim(UninstallCommand) <> '');
end;

function SplitCommandLine(const CommandLine: string; var FileName: string; var Parameters: string): Boolean;
var
  TrimmedCommand: string;
  ClosingQuotePos: Integer;
  SeparatorPos: Integer;
begin
  Result := False;
  FileName := '';
  Parameters := '';
  TrimmedCommand := Trim(CommandLine);
  if TrimmedCommand = '' then
    Exit;

  if TrimmedCommand[1] = '"' then
  begin
    ClosingQuotePos := Pos('"', Copy(TrimmedCommand, 2, MaxInt));
    if ClosingQuotePos = 0 then
      Exit;

    ClosingQuotePos := ClosingQuotePos + 1;
    FileName := Copy(TrimmedCommand, 2, ClosingQuotePos - 2);
    Parameters := Trim(Copy(TrimmedCommand, ClosingQuotePos + 1, MaxInt));
    Result := True;
    Exit;
  end;

  SeparatorPos := Pos(' ', TrimmedCommand);
  if SeparatorPos = 0 then
  begin
    FileName := TrimmedCommand;
    Result := True;
    Exit;
  end;

  FileName := Copy(TrimmedCommand, 1, SeparatorPos - 1);
  Parameters := Trim(Copy(TrimmedCommand, SeparatorPos + 1, MaxInt));
  Result := True;
end;

function WaitForExistingInstallRemoval(): Boolean;
var
  RetryIndex: Integer;
  RemainingUninstallCommand: string;
begin
  Result := False;
  for RetryIndex := 1 to 10 do
  begin
    if not TryGetExistingUninstaller(RemainingUninstallCommand) then
    begin
      Result := True;
      Exit;
    end;

    Sleep(1000);
  end;
end;

function PromptForExistingInstallAction(const UninstallCommand: string): Boolean;
var
  ButtonResult: Integer;
  EffectiveUninstallCommand: string;
  UninstallFileName: string;
  UninstallParameters: string;
  ExecResult: Integer;
begin
  if WizardSilent then
    ButtonResult := IDYES
  else
    ButtonResult := MsgBox(
      'Praxiom risulta giá installato su questo computer.' + #13#10 + #13#10 +
      'La versione corrente verra rimossa e l''installazione continuera automaticamente al termine della disinstallazione.' + #13#10 + #13#10 +
      'Scegli "Si" per continuare oppure "No" per annullare l''installazione.',
      mbConfirmation,
      MB_YESNO or MB_DEFBUTTON2
    );

  if ButtonResult = IDYES then
  begin
    EffectiveUninstallCommand := UninstallCommand;
    if WizardSilent then
    begin
      if not TryGetExistingQuietUninstaller(EffectiveUninstallCommand) then
        EffectiveUninstallCommand := EffectiveUninstallCommand + ' /VERYSILENT /SUPPRESSMSGBOXES /NORESTART';
    end;

    if not SplitCommandLine(EffectiveUninstallCommand, UninstallFileName, UninstallParameters) then
      MsgBox(
        'Installazione interrotta. Impossibile individuare il programma di disinstallazione esistente. Disinstalla manualmente il software da "Programmi e funzionalita" e riprova.',
        mbError,
        MB_OK
      )
    else if not Exec(UninstallFileName, UninstallParameters, '', SW_SHOWNORMAL, ewWaitUntilTerminated, ExecResult) then
      MsgBox(
        'Installazione interrotta. Impossibile avviare il programma di disinstallazione esistente. Disinstalla manualmente il software da "Programmi e funzionalita" e riprova.',
        mbError,
        MB_OK
      )
    else if not WaitForExistingInstallRemoval() then
      MsgBox(
        'Installazione interrotta. La disinstallazione della versione esistente non e stata completata correttamente.' + #13#10 +
        'Verifica che Praxiom non risulti piu installato in "Programmi e funzionalita" e riprova.',
        mbError,
        MB_OK
      )
    else
    begin
      Result := True;
      Exit;
    end;
  end;

  Result := False;
end;

function ValidateSelectedLicense(): Boolean;
var
  ValidatorExe: string;
  ValidatorStarted: Boolean;
  CmdResult: Integer;
  Parameters: string;
begin
  Result := False;

  // The progress page hides navigation and file controls while Setup processes messages.
  try
    LicenseProgressPage.Show;
    LicenseProgressPage.Animate;
    ExtractTemporaryFile('Praxiom.LicenseGenerator.exe');
    ValidatorExe := ExpandConstant('{tmp}\Praxiom.LicenseGenerator.exe');
    Parameters :=
      'validate --license-file ' + AddQuotes(Trim(LicensePage.Values[0])) +
      ' --allowed-username ' + AddQuotes(GetAllowedUsername(''));
    ValidatorStarted := Exec(ValidatorExe, Parameters, '', SW_HIDE, ewWaitUntilTerminated, CmdResult);
  finally
    LicenseProgressPage.Hide;
  end;

  if not ValidatorStarted then
  begin
    MsgBox('File di licenza non valido. Contatta il fornitore del software.', mbError, MB_OK);
    Exit;
  end;

  if CmdResult = 0 then
  begin
    Result := True;
    Exit;
  end;

  case CmdResult of
    2:
      MsgBox('File di licenza non trovato.', mbError, MB_OK);
    3:
      MsgBox('Questa licenza non e valida per questo computer.', mbError, MB_OK);
    4:
      MsgBox('La licenza non e valida per questo utente Windows.', mbError, MB_OK);
    5:
      MsgBox('File di licenza non valido. Contatta il fornitore del software.', mbError, MB_OK);
    6:
      MsgBox('Il file di licenza non e valido o e danneggiato.', mbError, MB_OK);
    else
      MsgBox('File di licenza non valido. Contatta il fornitore del software.', mbError, MB_OK);
  end;
end;

function IsDigits(const Value: string): Boolean;
var
  I: Integer;
begin
  Result := Length(Value) > 0;
  if not Result then
    Exit;
  for I := 1 to Length(Value) do
  begin
    if (Value[I] < '0') or (Value[I] > '9') then
    begin
      Result := False;
      Exit;
    end;
  end;
end;

function LastColonPos(const Value: string): Integer;
var
  I: Integer;
begin
  Result := 0;
  for I := Length(Value) downto 1 do
  begin
    if Value[I] = ':' then
    begin
      Result := I;
      Exit;
    end;
  end;
end;

function ExtractPortFromUrl(const Url: string): Integer;
var
  PrefixPos: Integer;
  HostAndPort: string;
  ColonPos: Integer;
  PortText: string;
begin
  Result := 0;
  PrefixPos := Pos('://', Url);
  if PrefixPos = 0 then
    Exit;
  HostAndPort := Copy(Url, PrefixPos + 3, MaxInt);
  ColonPos := LastColonPos(HostAndPort);
  if ColonPos = 0 then
    Exit;
  PortText := Copy(HostAndPort, ColonPos + 1, MaxInt);
  if (Pos('/', PortText) > 0) or (not IsDigits(PortText)) then
    Exit;
  Result := StrToInt(PortText);
end;

function IsValidServiceUrl(const Url: string): Boolean;
var
  LowerUrl: string;
  PrefixPos: Integer;
  HostAndPort: string;
  ColonPos: Integer;
  HostText: string;
  PortValue: Integer;
begin
  Result := False;
  LowerUrl := LowerCase(Trim(Url));
  if (Pos('http://', LowerUrl) <> 1) and (Pos('https://', LowerUrl) <> 1) then
    Exit;

  PrefixPos := Pos('://', LowerUrl);
  HostAndPort := Copy(LowerUrl, PrefixPos + 3, MaxInt);
  if Pos('/', HostAndPort) > 0 then
    Exit;

  ColonPos := LastColonPos(HostAndPort);
  if ColonPos = 0 then
    Exit;

  HostText := Copy(HostAndPort, 1, ColonPos - 1);
  if Trim(HostText) = '' then
    Exit;

  PortValue := ExtractPortFromUrl(LowerUrl);
  if (PortValue < 1) or (PortValue > 65535) then
    Exit;

  Result := True;
end;

function IsPortInUse(PortValue: Integer): Boolean;
var
  CmdResult: Integer;
  OutputFile: string;
  OutputText: AnsiString;
begin
  Result := False;
  if PortValue <= 0 then
    Exit;

  OutputFile := ExpandConstant('{tmp}\port-check.txt');
  if FileExists(OutputFile) then
    DeleteFile(OutputFile);

  Exec(
    ExpandConstant('{cmd}'),
    '/C netstat -ano | findstr /R /C:":' + IntToStr(PortValue) + ' .*LISTENING" > "' + OutputFile + '"',
    '',
    SW_HIDE,
    ewWaitUntilTerminated,
    CmdResult
  );

  if CmdResult = 0 then
  begin
    if LoadStringFromFile(OutputFile, OutputText) then
      Result := Trim(String(OutputText)) <> '';
  end;
end;

function GetUninstallParams(Value: string): string;
begin
  Result := '--silent';
end;

procedure BeginServiceConfiguration();
begin
  // File copying is complete. Service setup and optional restore have no measured progress.
  WizardForm.ProgressGauge.Style := npbstMarquee;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  StatusFile: string;
  StatusText: AnsiString;
  RestoreResult: Integer;
begin
  if CurStep <> ssPostInstall then
    Exit;

  StatusFile := ExpandConstant('{app}\_setup\install.status');
  if not FileExists(StatusFile) then
    Exit;

  if LoadStringFromFile(StatusFile, StatusText) then
  begin
    if Pos('ERROR', UpperCase(String(StatusText))) > 0 then
    begin
      InstallFailed := True;
      InstallFailedMessage :=
        'Praxiom non e stato configurato correttamente.' + #13#10 +
        'Apri "' + ExpandConstant('{app}\_setup\install.log') + '" per i dettagli.';
      Exit;
    end;

    if Pos('WARNING', UpperCase(String(StatusText))) > 0 then
      MsgBox(
        'Installazione completata con avvisi. Apri "' +
        ExpandConstant('{app}\_setup\install.log') + '" per i dettagli.',
        mbInformation,
        MB_OK
      );
  end;

  if not ShouldRestoreDatabase() then
    Exit;

  // Restores run after install.bat finishes so the service and helper scripts already exist in ProgramData.
  WizardForm.StatusLabel.Caption := 'Ripristino del database in corso...';
  WizardForm.StatusLabel.Update;
  if not Exec(
    ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
    '-NoProfile -ExecutionPolicy Bypass -File ' +
      AddQuotes(ExpandConstant('{app}\_setup\restore_script.ps1')) +
      ' -BackupPath ' + AddQuotes(GetRestoreBackupPath()),
    '',
    SW_HIDE,
    ewWaitUntilTerminated,
    RestoreResult
  ) then
  begin
    InstallFailed := True;
    InstallFailedMessage :=
      'Praxiom non e stato configurato correttamente.' + #13#10 +
      'Impossibile avviare lo script di ripristino del database.' + #13#10 +
      'Apri "' + ExpandConstant('{app}\_setup\install.log') + '" per i dettagli.';
    MsgBox(
      'Impossibile avviare lo script di ripristino del database. Potrai eseguirlo manualmente in seguito da "' +
      ExpandConstant('{app}\_setup\restore_script.ps1') + '".',
      mbError,
      MB_OK
    );
    Exit;
  end;

  if RestoreResult <> 0 then
  begin
    InstallFailed := True;
    InstallFailedMessage :=
      'Praxiom non e stato configurato correttamente.' + #13#10 +
      'Il ripristino del database non é riuscito.' + #13#10 +
      'Apri "' + ExpandConstant('{app}\_setup\install.log') + '" per i dettagli.';
    MsgBox(
      'Ripristino del database non riuscito. Verifica il file di backup selezionato ed esegui "' +
      ExpandConstant('{app}\_setup\restore_script.ps1') + '" manualmente se necessario.',
      mbError,
      MB_OK
    );
    Exit;
  end;

  MsgBox('Ripristino del database completato con successo.', mbInformation, MB_OK);
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID <> wpFinished then
    Exit;

  UpdateFinishedPage();
end;

procedure UpdateFinishedPage();
begin
  if not InstallFailed then
    Exit;

  WizardForm.FinishedHeadingLabel.Caption := 'Installazione non completata';
  WizardForm.FinishedLabel.Caption := InstallFailedMessage;
  WizardForm.RunList.Visible := False;
end;
