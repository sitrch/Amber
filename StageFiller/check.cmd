@echo off
REM StageFiller enforcement check (methodology Docs/prompt-to-tests-methodology.md s.6)
dotnet test StageFiller.Tests\StageFiller.Tests.csproj --nologo
if errorlevel 1 exit /b 1
python validate_agent_behavior.py
if errorlevel 1 exit /b 1
echo === ALL CHECKS PASSED ===
