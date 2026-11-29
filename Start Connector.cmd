@echo off
rem Start the connector by hand (it is already running if Install.cmd was used) and open its page.
wscript.exe "%~dp0start-hidden.vbs" --open
