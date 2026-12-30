#ifdef VendorSimulation
#define MyAppName "Praxiom SIMULATION - SOLO TEST"
#else
#define MyAppName "Praxiom"
#endif
#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif

[Setup]
AppId={{A53D1775-E8B2-4E8D-9FB3-52312AA1E7A4}
AppName={#MyAppName}
AppVersion={#AppVersion}
#ifdef VendorSimulation
VersionInfoDescription=Praxiom SIMULATION - SOLO TEST
#endif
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
AllowCancelDuringInstall=no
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
Source: "configure.ps1"; DestDir: "{app}\_setup"; Flags: ignoreversion
Source: "uninstall.bat"; DestDir: "{app}\_setup"; Flags: ignoreversion
Source: "backup_script.ps1"; DestDir: "{app}\_setup"; Flags: ignoreversion
Source: "restore_script.ps1"; DestDir: "{app}\_setup"; Flags: ignoreversion
Source: "tmp\LicenseValidator\Praxiom.LicenseGenerator.exe"; DestDir: "{app}\_setup"; DestName: "setup-helper.exe"; Flags: ignoreversion
Source: "tmp\LicenseValidator\Praxiom.LicenseGenerator.exe"; Flags: dontcopy
Source: "tmp\LicenseValidator\migration-trust.sha256"; DestDir: "{app}\_setup"; Flags: ignoreversion

[Run]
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
  DefaultServicePort = '5000';

var
  LicensePage: TInputFileWizardPage;
  LicenseProgressPage: TOutputMarqueeProgressWizardPage;
  ValidatedLicensePath: string;
  RestoreOptionPage: TInputOptionWizardPage;
  RestoreFilePage: TInputFileWizardPage;
  LicenseRequestNoteLabel: TNewStaticText;
  LicenseMachineIdLabel: TNewStaticText;
  LicenseAllowedUserLabel: TNewStaticText;
  FingerprintEdit: TNewEdit;
  FingerprintStatus: TNewStaticText;
  LicenseMachineIdEdit: TNewEdit;
  LicenseAllowedUserEdit: TNewEdit;
  InstallFailed: Boolean;

function InitializeSetup(): Boolean; forward;
function GetMachineId(Value: string): string; forward;
function GetAllowedUsername(Value: string): string; forward;

function TryGetExistingUninstaller(var UninstallCommand: string): Boolean; forward;
function PromptForExistingInstallAction(const UninstallCommand: string): Boolean; forward;
function IsValidServiceUrl(const Url: string): Boolean; forward;
function ExtractPortFromUrl(const Url: string): Integer; forward;
function IsPortInUse(PortValue: Integer): Boolean; forward;
function GetUninstallParams(Value: string): string; forward;
function ShouldRestoreDatabase(): Boolean; forward;
function GetRestoreBackupPath(): string; forward;
function ValidateSelectedLicense(): Boolean; forward;
function ShouldOpenInstalledApplication(): Boolean; forward;

function InitializeSetup(): Boolean;
var
  ExistingUninstaller: string;
begin
  Result := True;

  #ifdef VendorSimulation
  if (CompareText(GetUserNameString, 'WDAGUtilityAccount') <> 0) then
  begin
    MsgBox('Simulazione riservata a Windows Sandbox.', mbError, MB_OK);
    Result := False;
    Exit;
  end;
  #endif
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

procedure CopyFingerprint(Sender: TObject);
begin
  FingerprintEdit.SelectAll;
  SendMessage(FingerprintEdit.Handle, $0301, 0, 0); { WM_COPY }
  FingerprintStatus.Caption := 'Codice copiato negli appunti.';
end;

procedure ShowFingerprint(const Fingerprint: string);
var
  Dialog: TSetupForm;
  Note: TNewStaticText;
  CopyButton, CloseButton: TNewButton;
begin
  Dialog := CreateCustomForm(ScaleX(610), ScaleY(150), False, True);
  try
    Dialog.Caption := 'Conferma richiesta di attivazione';
    Dialog.Position := poScreenCenter;
    Note := TNewStaticText.Create(Dialog);
    Note.Parent := Dialog;
    Note.Left := ScaleX(16);
    Note.Top := ScaleY(14);
    Note.Caption := 'Invia la richiesta al fornitore e conferma il codice SHA-256 tramite un canale separato.';
    FingerprintEdit := TNewEdit.Create(Dialog);
    FingerprintEdit.Parent := Dialog;
    FingerprintEdit.SetBounds(ScaleX(16), ScaleY(40), Dialog.ClientWidth - ScaleX(32), ScaleY(24));
    FingerprintEdit.ReadOnly := True;
    FingerprintEdit.Text := Fingerprint;
    CopyButton := TNewButton.Create(Dialog);
    CopyButton.Parent := Dialog;
    CopyButton.SetBounds(ScaleX(16), ScaleY(104), ScaleX(190), ScaleY(28));
    CopyButton.Caption := 'Copia codice SHA-256';
    CopyButton.OnClick := @CopyFingerprint;
    FingerprintStatus := TNewStaticText.Create(Dialog);
    FingerprintStatus.Parent := Dialog;
    FingerprintStatus.Left := ScaleX(16);
    FingerprintStatus.Top := ScaleY(74);
    CloseButton := TNewButton.Create(Dialog);
    CloseButton.Parent := Dialog;
    CloseButton.SetBounds(Dialog.ClientWidth - ScaleX(110), ScaleY(104), ScaleX(94), ScaleY(28));
    CloseButton.Caption := 'Chiudi';
    CloseButton.Cancel := True;
    CloseButton.ModalResult := mrOk;
    Dialog.ShowModal;
  finally
    Dialog.Free;
  end;
end;

procedure ExportActivation(Sender: TObject);
var
  FileName: string;
  Code: Integer;
begin
  FileName := 'activation-request.json';
  if not GetSaveFileName('Esporta richiesta di attivazione', FileName, '',
    'Richiesta (*.json)|*.json', 'json') then Exit;
  if FileExists(FileName) then begin
    MsgBox('Scegli un nuovo nome per il file.', mbError, MB_OK);
    Exit;
  end;
  ExtractTemporaryFile('Praxiom.LicenseGenerator.exe');
  if Exec(ExpandConstant('{tmp}\Praxiom.LicenseGenerator.exe'),
    'setup-request ' + AddQuotes(Trim(LicenseAllowedUserEdit.Text)) + ' ' + AddQuotes(FileName),
    '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0) then
    ShowFingerprint(Uppercase(GetSHA256OfFile(FileName)))
  else
    MsgBox('Impossibile esportare la richiesta. Verifica utente e chiave locale.', mbError, MB_OK);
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
  ExportButton: TNewButton;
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
    'Senza file viene mantenuta la licenza esistente o avviata una nuova prova.'
  );
  LicensePage.Add('File licenza:', 'File licenza (*.dat)|*.dat|Tutti i file (*.*)|*.*', '.dat');
  LicensePage.Values[0] := ExpandConstant('{param:LICENSE|}');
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
  LicenseRequestNoteLabel.Height := ScaleY(24);
  LicenseRequestNoteLabel.Caption := 'Per attivare una prova, esporta la richiesta dopo averla installata.';
  LicenseRequestNoteLabel.WordWrap := True;
  ExportButton := TNewButton.Create(LicensePage);
  ExportButton.Parent := LicensePage.Surface;
  ExportButton.Left := LicenseRequestNoteLabel.Left;
  ExportButton.Top := LicenseRequestNoteLabel.Top + LicenseRequestNoteLabel.Height;
  ExportButton.Width := ScaleX(220);
  ExportButton.Height := ScaleY(24);
  ExportButton.Caption := 'Esporta richiesta di attivazione';
  ExportButton.OnClick := @ExportActivation;

  ShiftAmount :=
    (ExportButton.Top + ExportButton.Height + RowSpacing) -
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


function GetConfiguredUrl(Value: string): string;
var
  Port: Integer;
begin
  Port := StrToIntDef(ExpandConstant('{param:PORT|' + DefaultServicePort + '}'), 0);
  if (Port < 1) or (Port > 65535) then
    RaiseException('Porta del servizio non valida.');
  Result := 'http://localhost:' + IntToStr(Port);
end;

function GetInstallParams(Value: string): string;
begin
  Result :=
    '--silent --allowed-username ' + AddQuotes(GetAllowedUsername('')) +
    ' --app-url ' + AddQuotes(GetConfiguredUrl(''));
  if Trim(LicensePage.Values[0]) <> '' then
    Result := Result + ' --license-file ' + AddQuotes(LicensePage.Values[0]);
  if ShouldRestoreDatabase() then
    Result := Result + ' --skip-auto-db-restore';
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

function PromptForExistingInstallAction(const UninstallCommand: string): Boolean;
begin
  Result := True;
  if WizardSilent then Exit;
  Result := (MsgBox(
    'Praxiom risulta gia installato. Continuare con la reinstallazione mantenendo i dati locali?',
    mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES);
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
      'setup-check ' + AddQuotes(GetAllowedUsername('')) + ' ' + AddQuotes(Trim(LicensePage.Values[0]));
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
    20: MsgBox('Licenza o chiave non compatibile con questo computer o con i dati esistenti.', mbError, MB_OK);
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

function PrepareToInstall(var NeedsRestart: Boolean): string;
var
  StatusFile: string;
  StatusText: AnsiString;
  Code: Integer;
  Started: Boolean;
begin
  Result := 'Configurazione non riuscita.';
  LicenseProgressPage.SetText('Configurazione del servizio Windows in corso...', '');
  LicenseProgressPage.Show;
  try
    LicenseProgressPage.Animate;
    ExtractTemporaryFile('Service.7z');
    ExtractTemporaryFile('7z.exe');
    ExtractTemporaryFile('7z.dll');
    ExtractTemporaryFile('install.bat');
    ExtractTemporaryFile('configure.ps1');
    ExtractTemporaryFile('backup_script.ps1');
    ExtractTemporaryFile('restore_script.ps1');
    ExtractTemporaryFile('setup-helper.exe');
    StatusFile := ExpandConstant('{tmp}\install.status');
    if FileExists(StatusFile) and not DeleteFile(StatusFile) then
      RaiseException('Impossibile inizializzare lo stato di installazione.');
    if ShouldRestoreDatabase() then
      if not SetEnvironmentVariable('PRAXIOM_RESTORE_SOURCE', GetRestoreBackupPath()) then
        RaiseException('Impossibile configurare il ripristino.');
    try
      Started := Exec(ExpandConstant('{tmp}\install.bat'), GetInstallParams(''),
        '', SW_HIDE, ewWaitUntilTerminated, Code);
    finally
      SetEnvironmentVariable('PRAXIOM_RESTORE_SOURCE', '');
    end;
    ForceDirectories(ExpandConstant('{app}\_setup'));
    CopyFile(ExpandConstant('{tmp}\install.log'), ExpandConstant('{app}\_setup\install.log'), False);
    CopyFile(StatusFile, ExpandConstant('{app}\_setup\install.status'), False);
    if not LoadStringFromFile(StatusFile, StatusText) then
      StatusText := 'Stato di installazione non disponibile.';
    InstallFailed := not Started or (Code <> 0) or (Trim(String(StatusText)) <> 'SUCCESS');
    if InstallFailed then
      Result := 'Installazione non completata.' + #13#10 + String(StatusText)
    else begin
      Result := '';
      if ShouldRestoreDatabase() then
        SuppressibleMsgBox('Ripristino del database completato con successo.', mbInformation, MB_OK, IDOK);
    end;
  finally
    LicenseProgressPage.Hide;
  end;
end;
