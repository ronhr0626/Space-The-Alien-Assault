@echo off
rem Starts the game in test mode: only the city defense
cd /d "%~dp0"
dotnet run -- city
