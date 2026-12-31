{ Inno's Exec disables the wizard for its entire wait. Keep only the progress
  page interactive and wait on the process handle, not a status-file sentinel. }
type
  TStartup = record
    Size: LongWord;
    Reserved: array[1..25] of LongWord;
  end;
  TChild = record
    Process, Thread: THandle;
    ProcessId, ThreadId: LongWord;
  end;

function StartChild(ApplicationName, CommandLine: string; ProcessAttributes, ThreadAttributes: THandle;
  InheritHandles: Boolean; Flags: LongWord; Environment: THandle; Directory: string;
  var Startup: TStartup; var Child: TChild): Boolean;
  external 'CreateProcessW@kernel32.dll stdcall';
function WaitChild(Handle: THandle; Milliseconds: LongWord): LongWord;
  external 'WaitForSingleObject@kernel32.dll stdcall';
function ChildExitCode(Handle: THandle; var Code: Integer): Boolean;
  external 'GetExitCodeProcess@kernel32.dll stdcall';
function CloseChildHandle(Handle: THandle): Boolean;
  external 'CloseHandle@kernel32.dll stdcall';

procedure ReadPhases(const Path: string; var Seen: Integer);
var
  Lines: TArrayOfString;
begin
  if (Path = '') or not FileExists(Path) then Exit;
  if LoadStringsFromFile(Path, Lines) then
    while Seen < GetArrayLength(Lines) do begin
      SetupOutput(Lines[Seen], False, Seen = 0);
      Seen := Seen + 1;
    end;
end;

function RunChild(const Exe, Params, Folder, ProgressFile: string; var Code: Integer): Boolean;
var
  Startup: TStartup;
  Child: TChild;
  Seen: Integer;
  State: LongWord;
begin
  Result := False;
  Code := -1;
  if not Busy then Exit;
  if (ProgressFile <> '') and FileExists(ProgressFile) and not DeleteFile(ProgressFile) then Exit;
  Seen := 0;
  Startup.Size := 68;
  if not StartChild(Exe, '"' + Exe + '" ' + Params, 0, 0, False, $08000000,
    0, Folder, Startup, Child) then Exit;
  CloseChildHandle(Child.Thread);
  try
    repeat
      State := WaitChild(Child.Process, 40);
      if (State <> 0) and (State <> 258) then Exit;
      try
        ReadPhases(ProgressFile, Seen);
        LicenseProgressPage.Animate;
      except
        { Optional diagnostics must never interrupt the configuration transaction. }
        Log('Aggiornamento dettagli non disponibile.');
      end;
    until State = 0;
    Result := ChildExitCode(Child.Process, Code);
  finally
    CloseChildHandle(Child.Process);
  end;
end;

function RunBatch(const Script, Params: string; var Code: Integer): Boolean;
var
  Folder: string;
begin
  Folder := ExtractFileDir(Script);
  Result := RunChild(ExpandConstant('{cmd}'), '/D /V:OFF /S /C ""' + Script + '" ' + Params + '"',
    Folder, Folder + '\install.progress', Code);
end;

procedure Unpack(const Name: string; Count: Integer);
var
  I: Integer;
  Part, Target, Staging: string;
  Bytes: AnsiString;
begin
  Target := ExpandConstant('{tmp}\') + Name;
  if FileExists(Target) then Exit;
  Staging := Target + '.assembling';
  try
    for I := 0 to Count - 1 do begin
      Part := Name + '.' + IntToStr(I);
      ExtractTemporaryFile(Part);
      Part := ExpandConstant('{tmp}\') + Part;
      if not LoadStringFromFile(Part, Bytes) or not SaveStringToFile(Staging, Bytes, I <> 0) then
        RaiseException('Estrazione non riuscita. Verifica lo spazio disponibile.');
      DeleteFile(Part);
      LicenseProgressPage.Animate;
    end;
    if not RenameFile(Staging, Target) then
      RaiseException('Impossibile completare l’estrazione dei file.');
  finally
    if FileExists(Staging) then DeleteFile(Staging);
  end;
end;
