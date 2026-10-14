# Firefall Reconstruction Workspace Guidelines

In this workspace (`toskaman/PIN`), all agents operate under the **Firefall Research-First Multi-Version Reconstruction** doctrine.

- **Primary Skill**: Activate and adhere to [`.agents/skills/firefall-reconstruction/SKILL.md`](./.agents/skills/firefall-reconstruction/SKILL.md).
- **Absolute Scope**: These rules apply strictly to this repository and workspace (`PIN`). Never apply globally.
- **Evidence-First**: Never skip client/server inspection, static DB extraction (`clientdb.sd2`), protocol verification, or dual-log correlation (client + server logs).
- **Multi-Version Awareness**: Recognize that features may intentionally stem from distinct Firefall eras (2010 proto, 2012 CB, 0.6, 0.7.x, 0.8, 1.0, 1.6/1.7 prod-1962). Never overwrite intentional cross-version design.
- **Persistent Project Memory**: Maintain and synchronize `research/` with all discoveries, provenances, and test results.
