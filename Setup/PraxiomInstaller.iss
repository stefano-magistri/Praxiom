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
DisableReadyPage=no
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
  { Paths and licence identifiers are never shown in progress diagnostics. }
  DefaultServicePort = '5000';

var
  LicensePage: TInputFileWizardPage;
  LicenseProgressPage: TOutputMarqueeProgressWizardPage;
  ValidatedLicensePath: string;
  RestoreOptionPage: TInputOptionWizardPage;
  RestoreFilePage: TInputFileWizardPage;
  Journey: TInputOptionWizardPage;
  RequestPage, SavedPage, ValidPage, CheckedPage: TOutputMsgWizardPage;
  ExistingData, ExistingLicense, ExistingTrial, UsingInstalled, Installing, Configured: Boolean;
  MachineId, AllowedUsername: string;
  NextLeft, NextWidth, BackLeft: Integer;
  DetailsButton: TNewButton;
  Details: TNewMemo;
  Busy, CouldCancel: Boolean;
  InstallFailed: Boolean;

function InitializeSetup(): Boolean; forward;
function GetMachineId(Value: string): string; forward;
function GetAllowedUsername(Value: string): string; forward;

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

end;

procedure ResetRestoreSelection(Sender: TObject);
begin
  UsingInstalled := False;
  ValidatedLicensePath := '';
  RestoreOptionPage.SelectedValueIndex := 0;
  RestoreFilePage.Values[0] := '';
end;

function HasValidatedLicense(): Boolean;
begin
  Result := UsingInstalled or ((ValidatedLicensePath <> '') and
    (ValidatedLicensePath = Trim(LicensePage.Values[0])));
end;

function StartFresh(): Boolean;
begin
  Result := ExistingData and ExistingLicense and HasValidatedLicense() and
    (RestoreOptionPage.SelectedValueIndex = 2);
end;

procedure ToggleDetails(Sender: TObject);
begin
  Details.Visible := not Details.Visible;
  if Details.Visible then DetailsButton.Caption := 'Nascondi dettagli'
  else DetailsButton.Caption := 'Mostra dettagli';
end;

procedure Phase(const Title, Activity: string);
begin
  if Installing then begin
    WizardForm.PageNameLabel.Caption := 'Installazione di Praxiom';
    WizardForm.PageDescriptionLabel.Caption := '';
    LicenseProgressPage.SetText('Installazione di Praxiom in corso. Attendere prego…', '');
  end else begin
    WizardForm.PageNameLabel.Caption := Title;
    WizardForm.PageDescriptionLabel.Caption := '';
    LicenseProgressPage.SetText(Activity, '');
  end;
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
  if Busy then Cancel := False
  else if CurPageID = SavedPage.ID then Confirm := False;
end;

function ExportActivation(): Boolean;
var
  FileName: string;
  Code: Integer;
begin
  Result := False;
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
      'setup-request ' + AddQuotes(AllowedUsername) + ' ' + AddQuotes(FileName),
      '', SW_HIDE, ewWaitUntilTerminated, Code) then Code := -1;
  finally
    EndWork;
  end;
  Result := (Code = 0) and FileExists(FileName);
  if not Result then
    ReportFailure('Impossibile esportare la richiesta. Verifica utente e chiave locale.', Code);
end;

procedure InitializeWizard;
var
  DomainName: string;
  Intro: string;
begin
  NextLeft := WizardForm.NextButton.Left;
  NextWidth := WizardForm.NextButton.Width;
  BackLeft := WizardForm.BackButton.Left;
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
  ExistingLicense := FileExists(ExpandConstant('{commonappdata}\Praxiom\license.dat'));
  ExistingTrial := not ExistingLicense and (ExistingData or
    FileExists(ExpandConstant('{commonappdata}\Praxiom\secrets\encryption-key.json')));
  if ExistingLicense or ExistingTrial then
    Intro := 'Per disinstallare Praxiom usa Impostazioni > App > App installate di Windows.'
  else Intro := 'Se provieni dal programma precedente, attiva prima Praxiom. La migrazione avviene separatamente.';
  Journey := CreateInputOptionPage(wpWelcome, 'Attivazione Praxiom', 'Scegli come continuare.', Intro, True, False);
  if ExistingLicense then Journey.Add('Aggiorna la licenza')
  else Journey.Add('Ho già una licenza');
  Journey.Add('Richiedi una licenza');
  if ExistingLicense then Journey.Add('Aggiorna o ripara Praxiom')
  else if ExistingTrial then Journey.Add('Continua con la versione di prova')
  else Journey.Add('Prova gratuitamente Praxiom');
  RequestPage := CreateOutputMsgPage(Journey.ID, 'Richiedi una licenza', 'Richiesta di attivazione',
    'Esporta la richiesta su questo computer. Scegli dove salvare il file da inviare al fornitore.');
  SavedPage := CreateOutputMsgPage(RequestPage.ID, 'Richiesta salvata.', 'Invia il file al fornitore per ricevere la tua licenza.',
    'Puoi chiudere questa finestra e riaprire il programma di installazione sullo stesso computer quando ricevi la licenza.');
  LicensePage := CreateInputFilePage(SavedPage.ID, 'Seleziona la tua licenza',
    'Seleziona il file ricevuto dal fornitore per questo computer.', '');
  LicensePage.Add('File di licenza', 'File licenza (*.dat)|*.dat|Tutti i file (*.*)|*.*', '.dat');
  LicensePage.Values[0] := ExpandConstant('{param:LICENSE|}');
  if (ExistingLicense or WizardSilent) and (LicensePage.Values[0] = '') then Journey.SelectedValueIndex := 2
  else Journey.SelectedValueIndex := 0;
  ValidPage := CreateOutputMsgPage(LicensePage.ID, 'Licenza verificata', 'La licenza è valida per questo computer.',
    'Attivazione autorizzata. Prosegui per controllare i dati da utilizzare.');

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

  RestoreOptionPage := CreateInputOptionPage(ValidPage.ID, 'Database',
    'Scegli i dati da utilizzare.', 'Il ripristino sostituisce i dati locali con quelli del backup.', True, False);
  if ExistingData then RestoreOptionPage.Add('Mantieni il database esistente')
  else RestoreOptionPage.Add('Crea un nuovo database');
  RestoreOptionPage.Add('Ripristina da un backup');
  if ExistingData and ExistingLicense then RestoreOptionPage.Add('Crea un nuovo database');
  RestoreOptionPage.SelectedValueIndex := 0;

  RestoreFilePage := CreateInputFilePage(
    RestoreOptionPage.ID,
    'File di ripristino database',
    'Scegli il file di backup del database da ripristinare.',
    'Seleziona una copia offline (.db) per questo cliente.'
  );
  RestoreFilePage.Add('Percorso file di backup:', 'Backup database (*.db)|*.db|Tutti i file (*.*)|*.*', '.db');
  CheckedPage := CreateOutputMsgPage(RestoreFilePage.ID, 'Backup verificato',
    'Il backup è compatibile con la licenza.', 'Il ripristino avverrà durante l’installazione. Nessun dato è stato ancora modificato.');
  LicensePage.Edits[0].OnChange := @ResetRestoreSelection;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := not Busy;
  if Busy then Exit;

  if CurPageID = Journey.ID then begin
    ResetRestoreSelection(nil);
    if Journey.SelectedValueIndex <> 0 then LicensePage.Values[0] := '';
    if (Journey.SelectedValueIndex = 2) and ExistingLicense and not WizardSilent then begin
      UsingInstalled := True;
      Result := ValidateSelectedLicense();
      UsingInstalled := Result;
    end;
  end;
  if CurPageID = RequestPage.ID then Result := ExportActivation();
  if CurPageID = SavedPage.ID then Journey.SelectedValueIndex := 0;
  if (CurPageID = wpReady) and ExistingData and (ShouldRestoreDatabase() or StartFresh()) then
    Result := SuppressibleMsgBox('Sostituire i dati esistenti? Verrà conservata una copia di recupero.',
      mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES;
  if CurPageID = LicensePage.ID then
  begin
    ValidatedLicensePath := '';
    if Trim(GetMachineId('')) = '' then
    begin
      MsgBox('Impossibile identificare il computer. Contatta il fornitore del software.', mbError, MB_OK);
      Result := False;
      Exit;
    end;

    if Trim(GetAllowedUsername('')) = '' then
    begin
      MsgBox('Utente Windows non disponibile. Contatta il fornitore del software.', mbError, MB_OK);
      Result := False;
      Exit;
    end;

    if Trim(LicensePage.Values[0]) = '' then begin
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
  if (PageID = RequestPage.ID) or (PageID = SavedPage.ID) then
    Result := Journey.SelectedValueIndex <> 1
  else if (PageID = LicensePage.ID) or (PageID = ValidPage.ID) then
    Result := Journey.SelectedValueIndex <> 0
  else if PageID = RestoreOptionPage.ID then
    Result := not HasValidatedLicense() or ExistingTrial
  else if (PageID = RestoreFilePage.ID) or (PageID = CheckedPage.ID) then
    Result := not ShouldRestoreDatabase();
end;

function SetEnvironmentVariable(Name, Value: string): Boolean;
  external 'SetEnvironmentVariableW@kernel32.dll stdcall setuponly';


function GetConfiguredUrl(Value: string): string;
var
  Port, I: Integer;
  Command, Requested, Marker: string;
begin
  Requested := ExpandConstant('{param:PORT|}');
  if (Requested = '') and RegQueryStringValue(HKLM, 'SYSTEM\CurrentControlSet\Services\Praxiom.App', 'ImagePath', Command) then begin
    Marker := 'http://localhost:';
    I := Pos(Marker, Lowercase(Command));
    if I = 0 then RaiseException('Configurazione del servizio non riconosciuta. Contatta il fornitore.');
    I := I + Length(Marker);
    while I <= Length(Command) do begin
      if (Command[I] < '0') or (Command[I] > '9') then Break;
      Requested := Requested + Command[I];
      I := I + 1;
    end;
    if Requested = '' then RaiseException('Porta del servizio non valida.');
  end;
  if Requested = '' then Requested := DefaultServicePort;
  Port := StrToIntDef(Requested, 0);
  if (Port < 1) or (Port > 65535) then
    RaiseException('Porta del servizio non valida.');
  Result := 'http://localhost:' + IntToStr(Port);
end;

function GetInstallParams(Value: string): string;
begin
  Result :=
    '--silent --allowed-username ' + AddQuotes(GetAllowedUsername('')) +
    ' --app-url ' + AddQuotes(GetConfiguredUrl(''));
  if ValidatedLicensePath <> '' then
    Result := Result + ' --license-file ' + AddQuotes(ValidatedLicensePath);
  if StartFresh() then Result := Result + ' --new-database';
  if ShouldRestoreDatabase() then
    Result := Result + ' --skip-auto-db-restore';
end;

function UpdateReadyMemo(Space, NewLine, MemoUserInfoInfo, MemoDirInfo, MemoTypeInfo,
  MemoComponentsInfo, MemoGroupInfo, MemoTasksInfo: string): string;
var
  Operation, LicenseText, DataText: string;
begin
  Operation := 'Nuova installazione';
  if ExistingLicense or ExistingTrial then Operation := 'Aggiornamento o riparazione';
  if ExistingTrial and HasValidatedLicense() then Operation := 'Attivazione della prova';
  if ExistingLicense and (ValidatedLicensePath <> '') then Operation := 'Aggiornamento della licenza';
  LicenseText := 'Versione di prova';
  if HasValidatedLicense() then LicenseText := 'Licenza valida'
  else if ExistingLicense then LicenseText := 'Licenza esistente';
  if ExistingData then DataText := 'Mantieni il database esistente'
  else DataText := 'Crea un nuovo database';
  if ShouldRestoreDatabase() then DataText := 'Ripristina da un backup' + NewLine + 'Backup: ' + ExtractFileName(GetRestoreBackupPath());
  if StartFresh() then DataText := 'Crea un nuovo database e conserva una copia dei dati precedenti';
  Result := 'Operazione: ' + Operation + NewLine + 'Licenza: ' + LicenseText + NewLine +
    'Database: ' + DataText + NewLine + 'Destinazione: ' + ExpandConstant('{app}');
  if ExistingData and (StartFresh() or ShouldRestoreDatabase()) then
    Result := Result + NewLine + NewLine + 'Attenzione: i dati correnti verranno sostituiti.';
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  WizardForm.NextButton.Left := NextLeft;
  WizardForm.NextButton.Width := NextWidth;
  WizardForm.BackButton.Left := BackLeft;
  if (CurPageID = RequestPage.ID) or (CurPageID = SavedPage.ID) or
     (CurPageID = LicensePage.ID) or (CurPageID = RestoreFilePage.ID) then begin
    WizardForm.NextButton.Width := ScaleX(190);
    WizardForm.NextButton.Left := NextLeft + NextWidth - WizardForm.NextButton.Width;
    WizardForm.BackButton.Left := BackLeft + NextWidth - WizardForm.NextButton.Width;
  end;
  if CurPageID = RequestPage.ID then WizardForm.NextButton.Caption := 'Esporta richiesta di attivazione';
  if CurPageID = SavedPage.ID then begin
    WizardForm.CancelButton.Caption := 'Chiudi';
    WizardForm.NextButton.Caption := 'Ho ricevuto la licenza';
  end;
  if CurPageID = LicensePage.ID then WizardForm.NextButton.Caption := 'Verifica licenza';
  if CurPageID = RestoreFilePage.ID then WizardForm.NextButton.Caption := 'Verifica backup';
  if CurPageID = wpFinished then begin
    if Configured and not InstallFailed then begin
      WizardForm.FinishedLabel.Caption := 'Installazione di Praxiom completata.';
      if ShouldRestoreDatabase() then WizardForm.FinishedLabel.Caption :=
        WizardForm.FinishedLabel.Caption + #13#10 + 'Ripristino del database completato.';
    end;
  end;
end;

function ShouldOpenInstalledApplication(): Boolean;
begin
  Result := Configured and not InstallFailed;
end;

function GetMachineId(Value: string): string;
begin
  Result := MachineId;
end;

function GetAllowedUsername(Value: string): string;
begin
  Result := AllowedUsername;
end;

function ShouldRestoreDatabase(): Boolean;
begin
  // Also gates --skip-auto-db-restore and the post-install PowerShell invocation.
  Result := HasValidatedLicense() and not ExistingTrial and (RestoreOptionPage.SelectedValueIndex = 1);
end;

function GetRestoreBackupPath(): string;
begin
  Result := Trim(RestoreFilePage.Values[0]);
end;

function CheckParams(): string;
begin
  if UsingInstalled then Result := 'setup-installed ' + AddQuotes(GetAllowedUsername(''))
  else Result := 'setup-check ' + AddQuotes(GetAllowedUsername('')) + ' ' + AddQuotes(Trim(LicensePage.Values[0]));
end;

function ValidateBackup(): Boolean;
var
  Code: Integer;
begin
  BeginWork('Verifica del database', 'Controllo del backup selezionato...');
  try
    Result := Exec(ExpandConstant('{tmp}\Praxiom.LicenseGenerator.exe'),
      CheckParams() +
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
    Parameters := CheckParams();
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
    20: ReportFailure('Licenza incompatibile con i dati locali. Seleziona la licenza emessa per questo computer o richiedine una nuova.', CmdResult);
    2:
      MsgBox('File di licenza non trovato.', mbError, MB_OK);
    3:
      MsgBox('Licenza per un altro computer. Richiedi una nuova licenza da questo computer.', mbError, MB_OK);
    4:
      MsgBox('Accedi con l’utente Windows autorizzato o richiedi una nuova licenza.', mbError, MB_OK);
    5:
      MsgBox('File di licenza non valido. Contatta il fornitore del software.', mbError, MB_OK);
    6:
      MsgBox('File non valido o danneggiato. Seleziona il file originale ricevuto dal fornitore.', mbError, MB_OK);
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
  if Pos('|RECOVERED', Status) > 0 then
    Result := Result + 'Installazione precedente recuperata e servizio verificato. Controlla le opzioni e riprova.'
  else if Pos('|SERVICE_VERIFIED', Status) > 0 then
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
  if ((Journey.SelectedValueIndex = 0) and not HasValidatedLicense()) or
     (Journey.SelectedValueIndex = 1) or
     ((RestoreOptionPage.SelectedValueIndex = 1) and not ShouldRestoreDatabase()) or
     ((RestoreOptionPage.SelectedValueIndex = 2) and not StartFresh()) then begin
    Result := 'Operazione non confermata. Torna indietro e verifica la licenza e i dati selezionati.';
    Exit;
  end;
  InstallFailed := True;
  Installing := True;
  Configured := False;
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
      Configured := True;
    end;
  finally
    EndWork;
    Installing := False;
  end;
end;
