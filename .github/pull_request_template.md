Before: <!-- what a user or developer saw before this change -->

After: <!-- what they see now -->

How: <!-- the approach in a few sentences -->

Tested:
- <!-- the checks from AGENTS.md you ran, and any new tests -->

Not tested: <!-- what still needs a real server, real keys or real media -->

Checklist:
- [ ] All checks in AGENTS.md pass locally
- [ ] No media is deleted or overwritten, and every move goes through `SafeFileOperationService`
- [ ] Safe defaults are unchanged (or the maintainer approved the change)
- [ ] No credentials, real media or personal data in code, tests or logs
- [ ] Documents listed under "Definition of done" are updated
