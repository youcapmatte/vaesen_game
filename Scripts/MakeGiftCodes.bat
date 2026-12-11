@echo off
rem Makes gift codes for testers and campaigns, or lists a campaign's (see MakeGiftCodes.ps1).
rem Usage: MakeGiftCodes.bat -Campaign testers-2027 -Count 20 [-Product vaesen] [-Live] [-OutFile codes.csv]
rem        MakeGiftCodes.bat -Campaign testers-2027 -List [-Live]
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0MakeGiftCodes.ps1" %*
exit /b %errorlevel%
