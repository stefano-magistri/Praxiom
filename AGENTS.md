# Praxiom engineering coordination

The parent Codex session is the lead engineer. All agents must follow [CONTRIBUTING.md](CONTRIBUTING.md) and preserve its project constraints, quality gates and approval requirements. Only the lead delegates.

## Select reviewers

Handle simple, low-risk tasks directly. For non-trivial work, define the scope, exclusions and acceptance criteria first. Avoid delegation whenever the lead engineer can complete the task efficiently and reliably alone.

Use the table as a routing guide. Do not automatically combine matching rows.

- Select the minimum number of relevant agents from `.codex/agents/`. Assign each agent once.
- Delegate only when each specialist contributes a distinct perspective, independent verification or meaningful parallelism. When delegating simple or sequential work, prefer a single agent.
- For non-trivial tasks, briefly explain why each selected agent is needed.

| Work | Suggested reviewers |
| --- | --- |
| Application or database changes | `praxiom_architecture`, `praxiom_qa` |
| Authentication, authorization or licensing | `praxiom_security`, `praxiom_qa` |
| Backup, recovery or installer changes | `praxiom_devops`, `praxiom_security`, `praxiom_qa` |
| CI/CD, packaging or deployment | `praxiom_devops` |
| Documentation or user-facing behaviour changes | `praxiom_documentation` |
| Release readiness | `praxiom_devops`, `praxiom_qa` and specialists for the release contents |

For other non-trivial tasks, match reviewers to the affected areas using their role descriptions.

## Coordinate and decide

- Launch independent investigations in parallel, batching when capacity is limited. If delegation or a required role is unavailable, report the gap explicitly. Never simulate an agent.
- Give each reviewer a distinct question and request evidence with file paths, line numbers and verification limits. Default to read-only review. For authorised edits, assign one owner per file and keep unrelated work out of scope.
- Wait for delegated reviews. Challenge conflicting claims against source, configuration and test evidence. Consolidate the results against the acceptance criteria, separating verified defects, conditional risks, unresolved questions and recommendations.
- At consequential decisions or approval gates, explain the impact and pause the affected action until explicit approval covers it. A review or readiness assessment does not authorise execution.
