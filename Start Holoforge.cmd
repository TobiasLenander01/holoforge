@echo off
title Holoforge
cd /d "%~dp0"
where node >nul 2>nul || (echo Node.js is needed to run Holoforge. Install it from https://nodejs.org and try again. & pause & exit /b 1)
node server.mjs --open
if errorlevel 1 pause
