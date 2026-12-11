# Restore drills

The monthly restore test (T34 acceptance criteria 1, 2 and 4; plan §11). Procedure: [[docs/runbooks/postgres-pitr-restore#Monthly restore drill|runbook, Monthly restore drill]]. The workflow `restore-drill.yml` opens a GitHub issue with the checklist on the first Monday of every month (09:00 New York time). Back to [[docs/go-live/README|go-live hardening]].

| Date | Who | Restore time T | Server ready after | `payments.payments` rows at T: expected / restored | One-module path | Notes |
|---|---|---|---|---|---|---|
| 2026-12-11 | Claude (local rehearsal) | | | | `restore-module` dry run and apply on every module schema, two local databases (`RestoreModuleCommandTests`): row counts equal, previous rows kept in `<module>_pre_restore_*`, other modules untouched, mismatched migrations refused; consumer group rewind (`A_rewound_group_handles_again_only_what_came_after_the_time`) | Azure not deployed yet: the first Azure drill is open (criterion 1) |
