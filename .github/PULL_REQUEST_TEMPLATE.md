<!-- You can write in English or in Italian. / Puoi scrivere in inglese o in italiano. -->

## What changes and why / Cosa cambia e perché


## How it was checked / Come è stato verificato

<!-- The automated tests cover only what needs no screen, network or device. For anything that
     talks to a recorder or a camera, say on which model and firmware you tried it. -->

- [ ] `dotnet test` passes from the solution folder (it also checks the project rules in `CLAUDE.md`)
- [ ] `dotnet format CamelotView/CamelotView.sln --verify-no-changes` reports nothing
- [ ] Tried by hand in the program, on: <!-- model, firmware; or "no device needed" -->

## Checklist

- [ ] No passwords, serial numbers, MAC addresses, real installation addresses, firmware or captures in the changes
- [ ] The program still only reads from the devices (a new call to the recorder is listed in `ArchitectureRulesTests` and described in `docs/PROTOCOLLO.md`)
- [ ] New logic that needs no screen or network lives in its own class, with tests
- [ ] `CHANGELOG.md` updated, if users will notice the change
