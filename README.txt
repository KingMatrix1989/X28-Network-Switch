X28 Network Switch for Windows
==============================

QUICK START
1. Extract the ZIP and keep all files in the same folder.
2. Connect this PC to the router by Wi-Fi or Ethernet.
3. Double-click Start.cmd.
4. Enter the ROUTER username and password, then click Connect & check API.
5. Choose MCI, Irancell, Rightel, or Automatic.

The About button explains the observed Shatel/X28 switching problem, why this
tool was created, how the workaround works, and its scope and limitations.

No browser, Python installation, or administrator access is required.
Requires Windows PowerShell 5.1 and .NET Framework 4.5 or newer; both are
available on the PC used for validation. First startup takes a few seconds.
Start.ps1 compiles the editable X28Switch.cs source using Windows components,
then launches a native window. No permanent execution-policy change is made.

NETWORK SELECTION
MCI:        AT+COPS=1,2,"43211"
Irancell:   AT+COPS=1,2,"43235"
Rightel:    AT+COPS=1,2,"43220"
Automatic:  AT+COPS=0
Status:     AT+COPS?

Rightel uses MCC 432 / MNC 20, as listed in ITU Operational Bulletin 1260:
https://www.itu.int/dms_pub/itu-t/opb/sp/T-SP-OB.1260-2023-OAS-PDF-E.pdf#page=9
Rightel commands, response parsing and UI states have been tested with simulated
responses. A live Rightel connection has not been verified in this location.

Switching may interrupt internet service. Stay connected to the router LAN.
Automatic selection does not guarantee a particular operator; the SIM and
network control the outcome. The host network must allow your SIM to register.
If the requested network and mode are already active, no change command is sent.

The tool reads the actual COPS response to verify the selection; this is not
an internet connectivity test. On an uncertain result, click Refresh status.
There is no automatic replay, automatic fallback, or periodic network forcing.
To return to automatic selection, explicitly click Automatic.
If the session expires, click Connect & check API again.
The tool does not change APN, bands, or router reboot settings.

PASSWORD STORAGE
Passwords stay in memory unless you check Remember password.
Saved passwords use Windows DPAPI for the current Windows account. This does
not protect them from other software running as the same account.
With a saved password, the next launch signs in and reads status automatically;
it does not switch networks. Uncheck Remember password to remove the saved secret.

Settings: %LOCALAPPDATA%\X28NetworkSwitch\settings.json
Last status (no password/token): %LOCALAPPDATA%\X28NetworkSwitch\last-check.json
Temporary build: %LOCALAPPDATA%\X28NetworkSwitch\build
The temporary executable is removed after the tool closes normally.
No password or session token is included in the deliverable or test report.

Requests go directly to a private IPv4 LAN address. HTTP redirects and proxy
routing are disabled. The router uses HTTP, so use a trusted local network.

FIRMWARE API
Derived from this ZLT X28 firmware 1.5.0 web panel, not another model's API:
POST /cgi-bin/http.cgi, JSON body, application/x-www-form-urlencoded
232: sign-in challenge
100: sign-in using SHA-256(challenge + password)
233: refresh session token
270: AT command encoded as Base64 in atInfo; response in flag
The elapsed login-lockout field is interpreted as in the router's own code.
The login payload follows the web form with its auto-upgrade opt-in off.
Compatibility with other firmware versions has not been verified.

EDITING AND TESTS
Edit X28Switch.cs, close the tool, then double-click Start.cmd to rebuild.
The Tests folder contains isolated mock-API tests; they do not contact a router.
Run Tests\Run-tests.ps1 using Windows PowerShell 5.1.
Run Tests\UI-Regression.ps1 with Windows PowerShell 5.1 -STA for UI state checks.
Local validation notes may be kept in TEST-REPORT.txt; this machine-specific
report is excluded from Git. Test source files remain version-controlled.
