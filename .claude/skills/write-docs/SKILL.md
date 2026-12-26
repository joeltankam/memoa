---
name: write-docs
description: Writes and updates project documentation (README, docs pages, decision records) using the Diátaxis framework. Use when asked to document a feature, API, decision or process.
---

# Write documentation

1. Keep existing Cassy paths and follow `.github/instructions/markdown.instructions.md`. For new sections, use these Diátaxis types and suggested folders:

   | Type | Folder | Answers |
   | --- | --- | --- |
   | Tutorial | `docs/tutorials/` | "Teach me" |
   | How-to | `docs/how-to/` | "Help me do X" |
   | Reference | `docs/reference/` | "What exactly is it?" |
   | Explanation | `docs/explanation/` | "Why is it so?" |

   Decisions go in `docs/adr/NNNN-title.md` with Context, Decision and Consequences.

2. If the audience, goal or scope cannot be inferred, ask before writing. For a long new page, propose the outline first.
3. Take facts from the code and check every command and snippet. Do not invent behavior.
4. Write for the reader's goal: short sentences, active voice, runnable examples, relative links.
5. Link new pages from `docs/README.md`.
