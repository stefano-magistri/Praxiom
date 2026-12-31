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
SolidCompression=no
WizardStyle=modern
AllowCancelDuringInstall=no
SetupIconFile=..\Praxiom.App\wwwroot\favicon.ico
UninstallDisplayIcon={app}\Praxiom.App.exe

[Languages]
Name: "italian"; MessagesFile: "compiler:Languages\Italian.isl"

[Files]
Source: "..\Praxiom.App\wwwroot\favicon.ico"; DestDir: "{app}"; Flags: ignoreversion
Source: "tmp\Service.7z"; DestDir: "{app}\_setup"; Flags: ignoreversion nocompression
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
  Activate, Preserve: TNewRadioButton;
  DetailsButton: TNewButton;
  Details: TNewMemo;
  Busy, CouldCancel: Boolean;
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
function ValidateBackup(): Boolean; forward;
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
  if Trim(LicensePage.Values[0]) <> '' then Activate.Checked := True;
  ValidatedLicensePath := '';
  RestoreOptionPage.SelectedValueIndex := 0;
  RestoreFilePage.Values[0] := '';
end;

function HasValidatedLicense(): Boolean;
begin
  Result := (ValidatedLicensePath <> '') and
    (ValidatedLicensePath = Trim(LicensePage.Values[0]));
end;

procedure ChoosePreserve(Sender: TObject);
begin
  if Preserve.Checked then LicensePage.Values[0] := '';
end;

procedure ToggleDetails(Sender: TObject);
begin
  Details.Visible := not Details.Visible;
  if Details.Visible then DetailsButton.Caption := 'Nascondi dettagli'
  else DetailsButton.Caption := 'Mostra dettagli';
end;

procedure Phase(const Title, Activity: string);
begin
  WizardForm.PageNameLabel.Caption := Title;
  WizardForm.PageDescriptionLabel.Caption := Activity;
  LicenseProgressPage.SetText(Activity, '');
  Details.Lines.Add(GetDateTimeString('hh:nn:ss', ':', ':') + '  ' + Title + ' - ' + Activity);
  LicenseProgressPage.Animate;
end;

procedure BeginWork(const Title, Activity: string);
begin
  Busy := True;
  CouldCancel := WizardForm.CancelButton.Enabled;
  LicenseProgressPage.Show;
  WizardForm.CancelButton.Enabled := False;
  Phase(Title, Activity);
end;

procedure EndWork;
begin
  LicenseProgressPage.Hide;
  WizardForm.CancelButton.Enabled := CouldCancel;
  Busy := False;
end;

procedure ReportFailure(const MessageText: string; Code: Integer);
begin
  Details.Lines.Add('Errore - codice ' + IntToStr(Code));
  if WizardSilent then Exit;
  if TaskDialogMsgBox('Operazione non completata', MessageText, mbError, MB_YESNO, ['Mostra dettagli', 'Chiudi'], IDNO) = IDYES then
    MsgBox(Details.Text + #13#10 + 'Premi Ctrl+C per copiare.', mbInformation, MB_OK);
end;

procedure CancelButtonClick(CurPageID: Integer; var Cancel, Confirm: Boolean);
begin
  if Busy then Cancel := False;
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
  if Busy then Exit;
  FileName := 'activation-request.json';
  if not GetSaveFileName('Esporta richiesta di attivazione', FileName, '',
    'Richiesta (*.json)|*.json', 'json') then Exit;
  if FileExists(FileName) then begin
    MsgBox('Scegli un nuovo nome per il file.', mbError, MB_OK);
    Exit;
  end;
  BeginWork('Richiesta di licenza', 'Generazione della richiesta di attivazione...');
  try
    if not FileExists(ExpandConstant('{tmp}\Praxiom.LicenseGenerator.exe')) then
      ExtractTemporaryFile('Praxiom.LicenseGenerator.exe');
    if not Exec(ExpandConstant('{tmp}\Praxiom.LicenseGenerator.exe'),
      'setup-request ' + AddQuotes(Trim(LicenseAllowedUserEdit.Text)) + ' ' + AddQuotes(FileName),
      '', SW_HIDE, ewWaitUntilTerminated, Code) then Code := -1;
  finally
    EndWork;
  end;
  if Code = 0 then
    ShowFingerprint(Uppercase(GetSHA256OfFile(FileName)))
  else
    ReportFailure('Impossibile esportare la richiesta. Verifica utente e chiave locale.', Code);
end;

procedure InitializeWizard;
var
  DomainName: string;
  MachineId: string;
  AllowedUsername: string;
  ExistingData: Boolean;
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

  ExistingData := FileExists(ExpandConstant('{commonappdata}\Praxiom\app.db')) or
    FileExists(ExpandConstant('{commonappdata}\Praxiom\app_unencrypted.db')) or
    FileExists(ExpandConstant('{commonappdata}\Praxiom\_db_backup\app.db')) or
    FileExists(ExpandConstant('{commonappdata}\Praxiom\_db_backup\app_unencrypted.db'));
  LicensePage := CreateInputFilePage(wpWelcome, 'Licenza di Praxiom',
    'Scegli come continuare oppure esporta una richiesta per il fornitore.', '');
  LicensePage.Add('', 'File licenza (*.dat)|*.dat|Tutti i file (*.*)|*.*', '.dat');
  LicensePage.Values[0] := ExpandConstant('{param:LICENSE|}');
  Activate := TNewRadioButton.Create(LicensePage);
  Activate.Parent := LicensePage.Surface;
  Activate.SetBounds(0, 0, LicensePage.SurfaceWidth, ScaleY(20));
  Activate.Caption := 'Attiva con una licenza';
  LicensePage.Edits[0].Top := ScaleY(23);
  LicensePage.Buttons[0].Top := ScaleY(21);

  Preserve := TNewRadioButton.Create(LicensePage);
  Preserve.Parent := LicensePage.Surface;
  Preserve.SetBounds(0, ScaleY(53), LicensePage.SurfaceWidth, ScaleY(20));
  if FileExists(ExpandConstant('{commonappdata}\Praxiom\license.dat')) then
    Preserve.Caption := 'Mantieni la licenza esistente'
  else if ExistingData or FileExists(ExpandConstant('{commonappdata}\Praxiom\secrets\encryption-key.json')) then
    Preserve.Caption := 'Mantieni la configurazione esistente'
  else Preserve.Caption := 'Inizia una prova gratuita';
  Preserve.OnClick := @ChoosePreserve;
  if Trim(LicensePage.Values[0]) = '' then Preserve.Checked := True else Activate.Checked := True;

  ExportButton := TNewButton.Create(LicensePage);
  ExportButton.Parent := LicensePage.Surface;
  ExportButton.SetBounds(0, ScaleY(85), ScaleX(200), ScaleY(26));
  ExportButton.Caption := 'Richiedi una licenza';
  ExportButton.OnClick := @ExportActivation;

  LicenseMachineIdLabel := TNewStaticText.Create(LicensePage);
  LicenseMachineIdLabel.Parent := LicensePage.Surface;
  LicenseMachineIdLabel.Top := ScaleY(126);
  LicenseMachineIdLabel.Caption := 'ID computer:';
  LicenseMachineIdEdit := TNewEdit.Create(LicensePage);
  LicenseMachineIdEdit.Parent := LicensePage.Surface;
  LicenseMachineIdEdit.SetBounds(0, ScaleY(143), LicensePage.SurfaceWidth, ScaleY(21));
  LicenseMachineIdEdit.Text := MachineId;
  LicenseMachineIdEdit.ReadOnly := True;
  LicenseAllowedUserLabel := TNewStaticText.Create(LicensePage);
  LicenseAllowedUserLabel.Parent := LicensePage.Surface;
  LicenseAllowedUserLabel.Top := ScaleY(172);
  LicenseAllowedUserLabel.Caption := 'Utente Windows autorizzato:';
  LicenseAllowedUserEdit := TNewEdit.Create(LicensePage);
  LicenseAllowedUserEdit.Parent := LicensePage.Surface;
  LicenseAllowedUserEdit.SetBounds(0, ScaleY(189), LicensePage.SurfaceWidth, ScaleY(21));
  LicenseAllowedUserEdit.Text := AllowedUsername;
  LicenseAllowedUserEdit.ReadOnly := True;

  LicenseProgressPage := CreateOutputMarqueeProgressPage('Praxiom', 'Operazione in corso');
  DetailsButton := TNewButton.Create(LicenseProgressPage);
  DetailsButton.Parent := LicenseProgressPage.Surface;
  DetailsButton.SetBounds(0, ScaleY(72), ScaleX(140), ScaleY(24));
  DetailsButton.Caption := 'Mostra dettagli';
  DetailsButton.OnClick := @ToggleDetails;
  Details := TNewMemo.Create(LicenseProgressPage);
  Details.Parent := LicenseProgressPage.Surface;
  Details.SetBounds(0, ScaleY(102), LicenseProgressPage.SurfaceWidth, LicenseProgressPage.SurfaceHeight - ScaleY(104));
  Details.ScrollBars := ssVertical;
  Details.ReadOnly := True;
  Details.Visible := False;

  RestoreOptionPage := CreateInputOptionPage(LicensePage.ID, 'Database',
    'Scegli i dati da utilizzare.', 'Il ripristino sostituisce i dati locali con quelli del backup.', True, False);
  if ExistingData then RestoreOptionPage.Add('Mantieni il database esistente')
  else RestoreOptionPage.Add('Crea un nuovo database');
  RestoreOptionPage.Add('Ripristina da un backup');
  RestoreOptionPage.SelectedValueIndex := 0;

  RestoreFilePage := CreateInputFilePage(
    RestoreOptionPage.ID,
    'File di ripristino database',
    'Scegli il file di backup del database da ripristinare.',
    'Seleziona una copia offline (.db) per questo cliente.'
  );
  RestoreFilePage.Add('Percorso file di backup:', 'Backup database (*.db)|*.db|Tutti i file (*.*)|*.*', '.db');
  LicensePage.Edits[0].OnChange := @ResetRestoreSelection;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := not Busy;
  if Busy then Exit;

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

    if Activate.Checked and (Trim(LicensePage.Values[0]) = '') then begin
      MsgBox('Seleziona il file di licenza per attivare Praxiom.', mbError, MB_OK);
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
      MsgBox('Seleziona il file di backup da ripristinare.', mbError, MB_OK);
      Result := False;
      Exit;
    end;

    if ShouldRestoreDatabase() and (not FileExists(GetRestoreBackupPath())) then
    begin
      MsgBox('Il file di backup selezionato non esiste.', mbError, MB_OK);
      Result := False;
      Exit;
    end;
    if ShouldRestoreDatabase() then Result := ValidateBackup();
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

function ValidateBackup(): Boolean;
var
  Code: Integer;
begin
  BeginWork('Verifica del database', 'Controllo del backup selezionato...');
  try
    Result := Exec(ExpandConstant('{tmp}\Praxiom.LicenseGenerator.exe'),
      'setup-check ' + AddQuotes(GetAllowedUsername('')) + ' ' + AddQuotes(ValidatedLicensePath) +
      ' ' + AddQuotes(GetRestoreBackupPath()), '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
  finally
    EndWork;
  end;
  if not Result then begin
    ReportFailure('Backup non leggibile o incompatibile. Verifica la licenza e scegli un altro backup per questo cliente. I dati locali non sono stati modificati.', Code);
  end;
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
  BeginWork('Attivazione', 'Verifica della licenza...');
  try
    if not FileExists(ExpandConstant('{tmp}\Praxiom.LicenseGenerator.exe')) then
      ExtractTemporaryFile('Praxiom.LicenseGenerator.exe');
    ValidatorExe := ExpandConstant('{tmp}\Praxiom.LicenseGenerator.exe');
    Parameters :=
      'setup-check ' + AddQuotes(GetAllowedUsername('')) + ' ' + AddQuotes(Trim(LicensePage.Values[0]));
    ValidatorStarted := Exec(ValidatorExe, Parameters, '', SW_HIDE, ewWaitUntilTerminated, CmdResult);
  finally
    EndWork;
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
    20: ReportFailure('Licenza o chiave non compatibile con questo computer o con i dati esistenti.', CmdResult);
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

procedure SetupOutput(const Line: string; const Error, FirstLine: Boolean);
begin
  { Only known markers may enter the customer-visible history. }
  if Error then Exit;
  case Line of
    'PRAXIOM:PREPARE': Phase('Configurazione', 'Preparazione della configurazione protetta...');
    'PRAXIOM:EXTRACT': Phase('Estrazione dei file', 'Estrazione del pacchetto applicativo...');
    'PRAXIOM:CONFIG': Phase('Configurazione', 'Configurazione di Praxiom...');
    'PRAXIOM:VERIFY': Phase('Verifica del database', 'Controllo dei dati locali...');
    'PRAXIOM:BACKUP': Phase('Verifica del database', 'Controllo del backup selezionato...');
    'PRAXIOM:STOP': Phase('Servizio Windows', 'Arresto del servizio precedente...');
    'PRAXIOM:FILES': Phase('Installazione', 'Installazione dei file...');
    'PRAXIOM:BROWSER': Phase('Configurazione', 'Preparazione del browser per la stampa...');
    'PRAXIOM:SERVICE': Phase('Servizio Windows', 'Configurazione del servizio...');
    'PRAXIOM:START': Phase('Servizio Windows', 'Avvio e verifica del servizio...');
    'PRAXIOM:RESTORE': Phase('Ripristino del database', 'Ripristino dei dati dal backup...');
    'PRAXIOM:TASK': Phase('Configurazione', 'Pianificazione del backup automatico...');
    'PRAXIOM:RECOVERY': Phase('Recupero', 'Verifica dello stato precedente...');
  end;
end;

function FailureText(const Status: string): string;
begin
  if (Pos('ERROR: Ripristino del database', Status) = 1) or
     (Pos('ERROR: Verifica del backup', Status) = 1) then
    Result := 'Ripristino non riuscito. Controlla la licenza e il backup.'
  else Result := 'Installazione non completata.';
  Result := Result + #13#10;
  if Pos('|SERVICE_VERIFIED', Status) > 0 then
    Result := Result + 'Servizio precedente riavviato e verificato. Verifica la configurazione e riprova.'
  else if Pos('|FILES_VERIFIED', Status) > 0 then
    Result := Result + 'Ripristino dei file verificato. Controlla il servizio prima di riprovare.'
  else if Pos('|BEFORE_CHANGE', Status) > 0 then
    Result := Result + 'File applicativi e dati non sostituiti. Verifica la configurazione e riprova.'
  else
    Result := Result + 'Possibile installazione parziale. Non avviare Praxiom. Contatta l''assistenza prima di riprovare.';
end;

function PrepareToInstall(var NeedsRestart: Boolean): string;
var
  StatusFile: string;
  StatusText: AnsiString;
  Code: Integer;
  Started: Boolean;
begin
  Result := 'Configurazione non riuscita.';
  if Busy then Exit;
  InstallFailed := True;
  BeginWork('Estrazione dei file', 'Preparazione dei file di installazione...');
  try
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
      if not SetEnvironmentVariable('PRAXIOM_WIZARD', '1') then RaiseException('Avvio non riuscito.');
      Phase('Configurazione', 'Verifica dei parametri di installazione...');
      Started := ExecAndLogOutput(ExpandConstant('{tmp}\install.bat'), GetInstallParams(''),
        '', SW_HIDE, ewWaitUntilTerminated, Code, @SetupOutput);
    finally
      SetEnvironmentVariable('PRAXIOM_WIZARD', '');
      SetEnvironmentVariable('PRAXIOM_RESTORE_SOURCE', '');
    end;
    ForceDirectories(ExpandConstant('{app}\_setup'));
    CopyFile(ExpandConstant('{tmp}\install.log'), ExpandConstant('{app}\_setup\install.log'), False);
    CopyFile(StatusFile, ExpandConstant('{app}\_setup\install.status'), False);
    if not LoadStringFromFile(StatusFile, StatusText) then
      StatusText := 'Stato di installazione non disponibile.';
    InstallFailed := not Started or (Code <> 0) or (Trim(String(StatusText)) <> 'SUCCESS');
    if InstallFailed then begin
      Result := FailureText(String(StatusText));
      ReportFailure(Result, Code);
    end
    else begin
      Result := '';
      if ShouldRestoreDatabase() then
        SuppressibleMsgBox('Ripristino del database completato con successo.', mbInformation, MB_OK, IDOK);
    end;
  finally
    EndWork;
  end;
end;
