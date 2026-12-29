@echo off
setlocal EnableExtensions

set "interactive=1"
set "allowedUsername="
set "appUrl=http://localhost:5000"
set "licenseFile="
set "protectedSecret="
set "skipAutoDbRestore=0"
set "scriptDir=%~dp0"
set "logFile=%~dp0install.log"
set "statusFile=%~dp0install.status"
set "licenseValidatorExe=%scriptDir%setup-helper.exe"
set "licenseValidatorProject=%scriptDir%..\Praxiom.LicenseGenerator\Praxiom.LicenseGenerator.csproj"

> "%logFile%" echo [%date% %time%] Installer script started.
>> "%logFile%" echo [%date% %time%] Script path=%0
>> "%logFile%" echo [%date% %time%] Script dir=%scriptDir%
if exist "%statusFile%" del /q "%statusFile%" >nul 2>nul

:parseArgs
if "%~1"=="" goto argsDone
if /I "%~1"=="--silent" (
    set "interactive=0"
    shift
    goto parseArgs
)
if /I "%~1"=="--allowed-username" (
    if "%~2"=="" (
        echo Missing value for --allowed-username.
        if "%interactive%"=="1" pause
        exit /b 1
    )
    set "allowedUsername=%~2"
    shift
    shift
    goto parseArgs
)
if /I "%~1"=="--app-url" (
    if "%~2"=="" (
        echo Missing value for --app-url.
        if "%interactive%"=="1" pause
        exit /b 1
    )
    set "appUrl=%~2"
    shift
    shift
    goto parseArgs
)
if /I "%~1"=="--license-file" (
    if "%~2"=="" (
        echo Missing value for --license-file.
        if "%interactive%"=="1" pause
        exit /b 1
    )
    set "licenseFile=%~2"
    shift
    shift
    goto parseArgs
)
if /I "%~1"=="--protected-secret" (
    if "%~2"=="" (
        echo Missing value for --protected-secret.
        if "%interactive%"=="1" pause
        exit /b 1
    )
    set "protectedSecret=%~2"
    shift
    shift
    goto parseArgs
)
if /I "%~1"=="--skip-auto-db-restore" (
    set "skipAutoDbRestore=1"
    shift
    goto parseArgs
)
echo Unknown argument: %~1
if "%interactive%"=="1" pause
exit /b 1

:argsDone
if "%allowedUsername%"=="" (
    >> "%logFile%" echo [%date% %time%] ERROR: Missing required parameter --allowed-username.
    echo Missing required parameter --allowed-username.
    if "%interactive%"=="1" pause
    exit /b 1
)
if not exist "%protectedSecret%" (
    >> "%logFile%" echo [%date% %time%] ERROR: Missing required parameter --protected-secret.
    echo Missing required parameter --protected-secret.
    if "%interactive%"=="1" pause
    exit /b 1
)
if not "%licenseFile%"=="" if not exist "%licenseFile%" (
    >> "%logFile%" echo [%date% %time%] ERROR: License file "%licenseFile%" not found.
    echo License file not found: "%licenseFile%"
    if "%interactive%"=="1" pause
    exit /b 1
)
if not exist "%licenseValidatorExe%" (
    if exist "%scriptDir%tmp\LicenseValidator\Praxiom.LicenseGenerator.exe" (
        set "licenseValidatorExe=%scriptDir%tmp\LicenseValidator\Praxiom.LicenseGenerator.exe"
    )
)
rem A trial install must always recover the locally preserved database.
if not defined licenseFile set "skipAutoDbRestore=0"
echo %appUrl% | findstr /I "://">nul
if errorlevel 1 set "appUrl=http://%appUrl%"
>> "%logFile%" echo [%date% %time%] Parsed arguments. interactive=%interactive% appUrl=%appUrl% skipAutoDbRestore=%skipAutoDbRestore% licenseFile=%licenseFile%
if not "%licenseFile%"=="" (
    rem Installer-side validation prevents a mismatched license from being copied into ProgramData.
    call :validateLicense "%licenseFile%" "%allowedUsername%"
    if errorlevel 1 (
        if "%interactive%"=="1" pause
        exit /b 1
    )
) else (
    >> "%logFile%" echo [%date% %time%] No license file provided. Installation will continue with automatic trial mode.
)
call :validateUrl "%appUrl%"
if errorlevel 1 (
    >> "%logFile%" echo [%date% %time%] ERROR: Invalid app URL "%appUrl%".
    echo Invalid service URL. Use format: http://hostname:port or https://hostname:port
    if "%interactive%"=="1" pause
    exit /b 1
)

rem Check if the script is running as administrator.
net session >nul 2>&1
if %errorlevel% neq 0 (
    >> "%logFile%" echo [%date% %time%] ERROR: Script is not running as administrator.
    echo Please run this script as administrator.
    if "%interactive%"=="1" pause
    exit /b 1
)

rem Change to the directory where the script is located.
cd /d "%scriptDir%"

rem PowerShell owns the rollback boundary. Always propagate negative native exit codes too.
powershell -NoProfile -ExecutionPolicy Bypass -File "%scriptDir%configure.ps1" >> "%logFile%" 2>&1
if not "%errorlevel%"=="0" exit /b 1
if "%interactive%"=="1" start "" "%appUrl%"
exit /b 0


:validateLicense
setlocal EnableDelayedExpansion
set "licenseToValidate=%~1"
set "usernameToValidate=%~2"
set "validatorExitCode=9"
if not exist "%licenseValidatorExe%" (
    if exist "%licenseValidatorProject%" (
        dotnet run --project "%licenseValidatorProject%" -- validate --license-file "%licenseToValidate%" --allowed-username "%usernameToValidate%" >nul 2>&1
        set "validatorExitCode=!errorlevel!"
        goto validatorDone
    )

    >> "%logFile%" echo [%date% %time%] ERROR: License validator executable not found at "%licenseValidatorExe%".
    echo File di licenza non valido. Contatta il fornitore del software.
    endlocal & exit /b 1
)

"%licenseValidatorExe%" validate --license-file "%licenseToValidate%" --allowed-username "%usernameToValidate%" >nul 2>&1
set "validatorExitCode=%errorlevel%"
:validatorDone
if "!validatorExitCode!"=="0" (
    >> "%logFile%" echo [%date% %time%] License file pre-validation succeeded.
    endlocal & exit /b 0
)

rem Exit codes come from the bundled license helper and are mapped to the same messages used by the wizard.
if "!validatorExitCode!"=="2" (
    >> "%logFile%" echo [%date% %time%] ERROR: License file not found during validation.
    echo File di licenza non trovato.
    endlocal & exit /b 1
)
if "!validatorExitCode!"=="3" (
    >> "%logFile%" echo [%date% %time%] ERROR: License does not match this machine.
    echo Questa licenza non é valida per questo computer.
    endlocal & exit /b 1
)
if "!validatorExitCode!"=="4" (
    >> "%logFile%" echo [%date% %time%] ERROR: License does not match the configured Windows user.
    echo La licenza non é valida per questo utente Windows.
    endlocal & exit /b 1
)
if "!validatorExitCode!"=="6" (
    >> "%logFile%" echo [%date% %time%] ERROR: License file is invalid or corrupted.
    echo Il file di licenza non é valido o é danneggiato.
    endlocal & exit /b 1
)

>> "%logFile%" echo [%date% %time%] ERROR: License validation failed with exit code !validatorExitCode!.
echo File di licenza non valido. Contatta il fornitore del software.
endlocal & exit /b 1

:validateUrl
setlocal
set "urlToValidate=%~1"
set "URL_TO_VALIDATE=%urlToValidate%"
powershell -NoProfile -Command "$ErrorActionPreference='Stop'; $u=$env:URL_TO_VALIDATE; if($u -notmatch '^(https?)://[^/:\s]+:\d{1,5}$'){ exit 1 }; $port=[int]($u.Split(':')[-1]); if($port -lt 1 -or $port -gt 65535){ exit 1 } else { exit 0 }"
set "exitCode=%errorlevel%"
endlocal & exit /b %exitCode%
