# Crash reports and account activity

## What SGL sends

On a successful Discord sign-in, SGL records the account ID, Discord display name, UTC time and SGL version. Reopening SGL with a valid saved session updates the latest signed-in launch time and version separately. SGL keeps only the latest values per account in the private sharing database. These timestamps do not indicate who is currently online. Older clients do not supply this information.

**Settings → Automatically send SGL and Splitgate crash reports** is on by default. Turn it off to stop new crash reports and clear pending reports on this PC. This leaves the account activity record enabled. It also leaves **Collect stats** and manual bug reports unchanged.

When you are signed in, reports include your Discord ID, time of the error, SGL version, source, error code and up to 24 diagnostic entries.

- For SGL, the entries contain exception types and SGL method names. Recoverable interface errors are marked separately from startup failures and fatal exceptions.
- For Splitgate, SGL observes the verified game process while SGL is open. When the process exits, SGL checks for known crash codes and reads up to the last 128 KiB of the configured game log. Only fixed error categories, crash markers and recognized module names can leave the PC. An ordinary quit, a generic nonzero exit code or a reference to Crashpad alone does not trigger a report.
- Reports exclude raw log messages, player chat, lobby codes, command lines, paths, credentials and memory dumps. They are private and do not create GitHub issues.

## Delivery

A fatal SGL error is saved for the next signed-in launch. Other reports are sent in the background. Up to ten reports are queued under %LOCALAPPDATA%\SGL\Diagnostics and protected with Windows user encryption. Retries require the same account. SGL discards reports older than seven days during queue processing. The cloud marks reports for expiration after 30 days. The operator script hides expired reports. Database cleanup and backup rotation can take longer.

SGL cannot reliably report a power loss, Windows crash, forced termination, an early failure before monitoring starts, or an exit with no recognized crash evidence. Splitgate monitoring needs SGL running, an active sign-in and a detected game installation. It works independently of lobby hosting and match statistics.
