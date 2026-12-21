# What makes RoleCrew look machine-built, and the rules that stop it

The v0.1 and v0.2 builds have every screen the plan asked for, and they still read as generated. This page lists what gives that away, each with an example from the December 6, 2026 build, and the rule that replaces it. Every UI PR is checked against this page.

## 1. Features that are on screen but not wired

**Seen:** four rows in Settings, Runs and approvals, carry captions such as "Recorded now. Runs are not capped by it yet." and "Recorded now. Cloud providers are not dispatchable yet." The model picker in New run lists only Ollama, though Models shows seven providers.

**Rule:** a control ships only with the behaviour behind it. If the core cannot do it yet, the control is not shown. Captions that apologise for a missing feature are not allowed. A test fails the build if any string in `src/app/renderer` contains "not ... yet", "Recorded now" or "coming soon".

## 2. Success states that mean nothing happened

**Seen:** the bug-fix run ended "Done" after one round, with no changes, after the author agent asked the user to paste the code.

**Rule:** "Done" means the goal was met and the owner accepted it. Any other ending says what happened and what to do next: "Stopped after 1 round. No changes were proposed. Raise the round limit or give the crew a workspace." Use only the agent states in `CLAUDE.md`: Idle, Thinking, Working, Waiting for you, Blocked, Done, Failed.

## 3. Controls that do not apply here

**Seen:** the run header with Pause and Stop run stays on Models, Settings and Review, and shows for a run that has finished.

**Rule:** a control appears only where it acts on something on that screen, and only in states where it works. A finished run offers Export transcript and Run again, never Pause.

## 4. Fixed-height boxes inside large empty areas

**Seen:** the Ledger tab content sits in a box about 200 px tall with its own scrollbar and empty space below it. The Inspector span list shows two rows, then cuts off.

**Rule:** a tab's main content fills the tab. Only one region per view scrolls. A screenshot test at 1280 x 800 and 1920 x 1080 checks that the main region reaches the bottom of the tab.

## 5. Headings that repeat themselves

**Seen:** "MODELS / Models", "PREFERENCES / Settings", "REVIEW / Review" stacked on top of each other.

**Rule:** one heading per view. The tab already names the screen; do not add an eyebrow label that says the same thing.

## 6. Doubled chrome

**Seen:** the Windows menu bar (File, Edit, View, Window) above the app's own title bar menu (File, Run, View, Help).

**Rule:** no menu bar (v0.3, RD-04). The command palette holds every command (Ctrl K; type `>` for the list with shortcuts); the native menu is removed and its keyboard shortcuts stay.

## 7. Template text that disagrees with the thing it describes

**Seen:** the Bug fix template says "A lead, a researcher and a writer fix a bug with a test", but the crew has two agents. The model picker shows a badge reading "Unknown" with no subject.

**Rule:** copy that describes data is generated from that data or checked against it in a test. A badge names what it is about: "Price unknown".

## 8. Every screen built as a vertical form

**Seen:** New run sits at the bottom of the Welcome page below a setup checklist and templates. Crew settings and agent settings share one long column.

**Rule:** each task gets its own focused view, laid out as in `docs/design/mockups/v0.3/`. Group by task, not by data type.

## 9. A pass in one place, missed in another

**Seen:** UI-01 to UI-33 were all closed while the app still differs from their mockups in the ways above.

**Rule:** an issue closes only when its PR shows the app and the target mockup side by side at 1440 x 900 and lists every difference as fixed, kept on purpose with a reason, or moved to a new issue. The reviewer opens both images.

## 10. More code than the change needs

Generated code tends to add layers, options and abstractions nobody asked for. Keep the smallest change that meets the acceptance criteria and the tests. No new dependency, wrapper or config option without a line in the PR saying why.

## Copy checklist

Use this list for any user-facing string, and for README, PR and issue text:

- Name the real state and the action ("Lead wants to write 2 files"), not the engine ("dispatch preview awaiting approval").
- No filler ("seamlessly", "robust", "powerful", "Let's", "Great!"), no exclamation marks, no emoji, no em dashes.
- Sentence case for labels and buttons. Verbs on buttons.
- Numbers with units and tabular figures; money as `$0.84`.
- Empty states say why the area is empty and what makes it fill.

## Tools

These help but do not replace the rules above. Humanizer and unslop work on prose: use them on UI copy, docs and PR text, not on code. Ponytail pushes toward the smallest change. None of them can see the screen, so the side-by-side screenshot in rule 9 is still required.
