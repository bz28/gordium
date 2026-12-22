# Revit Documentation (apps/revit_documentation)

A side panel in Revit 2027 that helps an architect classify rooms.

It is for buildings under the Building Code of New York State. The Residential Code has no occupancy groups, so a building with homes in it is asked first which code it is built to. If the answer is the Residential Code, neither step applies, nothing is checked and nothing passes.

- **Step 1, Confirm room uses.** The panel suggests what each room is used for, mostly from its name. You confirm or correct it.
- **Step 2, Classify occupancies.** It suggests each room's occupancy group under the 2025 Building Code of New York State and cites the section. You approve it or choose another.
- **Step 4, Map fire protection.** It lists each wall and floor between rooms the code treats differently, the fire rating the code requires there (2025 BCNYS 508.4, 420, 509, Table 716.1(2)), and whether the rating typed on the wall, floor and door types meets it.
- **Step 5, Count occupants.** It counts the people each room is designed for (its occupant load): the room's area divided by the factor Table 1004.5 gives its function, rounded up, then added floor by floor. One click makes an "Occupant Load" room schedule, or fills in yours.

The panel reads and writes the model. A separate checker, in plain Python with no AI, decides what to suggest and what passes.

It does not do a full code review. It covers only these steps, and the architect makes every decision.

It is a separate add-in from Gordium's own (`apps/revit_addin`): its own name, folder and ribbon panel, so the two never clash. The checker it talks to is `packages/documentation_steps`.

## Install

You need Revit 2027, the .NET 10 SDK, and a Python with PyYAML: this repo's `.venv`, or any other. The checker's code is read from this clone, so nothing else needs installing.

1. Close Revit.
2. From this folder, in PowerShell: `powershell -ExecutionPolicy Bypass -File install.ps1` (`-Python <python.exe>` for another Python).
3. Open Revit. If the build is not signed (this computer's Gordium trial certificate, as `sign_addin.ps1` makes), Revit asks whether to load it.

It installs to `%LOCALAPPDATA%\GordiumDocs`, for your Windows user only, and runs the checker from this clone. After changing C#, install again. After changing Python or a rule, restart Revit. `-Remove` takes it out; marks already in projects stay.

## Use

1. Open a project. On the **Gordium** tab, in **Gordium File**, click **File**.
2. Tick the floor plans to check, then click **Check**. Only rooms on those plans' levels are checked. Clicking a plan's name opens it. Your ticks are remembered on this computer, not in the model.
3. Step 1: confirm the suggested uses, one by one or all at once. Choose a use where the panel has none. For an enclosed space with no room, choose **Place room** or **Not a room**.
4. Click **Next**.
5. Step 2: answer the questions, then approve the groups. The plan shows each room's group in colour. This is a preview, not part of the model. Click **Next**.
6. Step 3: every placed room needs its group approved in step 2 first ("no group needed" is an approval), on the floors ticked and the others. A floor with rooms only in another phase is named: add its rooms in the phase read, or tick **No occupied rooms on this floor in the finished building**. Each floor shows its area, measured from the walls and outlined in orange on the plan; give its story number above grade plane when asked. Give 0 only for a basement: the panel then shows the four tests of Section 202 and the floor is taken as a basement once you have ticked each one (until then it counts as a story). Where the building has more than one group, switch on the approach you choose (accessory, nonseparated or separated); one is on at a time, and switching it off again undoes the choice. An approach that fails can't be switched on. **Show the math** shows why.

7. Click **Next**. Step 4 lists every wall and floor between two rooms the code treats differently: different occupancy groups, a home and anything else, or a room you mark as one of Table 509.1's (a boiler room, a laundry). Each says why it needs protection, what rating is required, and the wall, floor and door types there now, with the Fire Rating typed on each type. Pick another type from a wall's or door's drop-down to change that one wall or door; where there is only a room separation line, picking a type places a wall along it. No rating typed, or one Gordium can't read (it reads "1 HR", "45 min", "1-1/2 hr"), is asked about and never passes. What this step doesn't check is listed at the bottom of the page.

8. Step 5: each room shows its count; open a row for its area, function, factor and calculation. Answer what is asked (fixed seats, a lobby's function, an outdoor area's load). A room whose factor is of the gross floor area also takes its share of the floor's corridors and walls, so it needs the floor's area from step 3. **Make the schedule** makes a room schedule named "Occupant Load" (Room, SF, Function, Factor, Result, a total for each floor); if the project already has an occupant schedule, **Update the schedule** writes the count into its own column wherever it is blank or lower. A higher count there is left as it is, and a column worked out by a formula is only compared, never changed. Loads you state yourself (an outdoor area's, the building official's approved number) are used and shown as a person's check, never as a pass.

9. Step 7, Connect rooms (2025 BCNYS §1016.2): Gordium lists every door once with the room on each side, and follows every room through doors, corridors and other rooms to the exits. You answer only what the model can't say, all on this page:
   - **Exits.** Gordium suggests the doors that lead outside or into a stair. Only your **Yes** makes one an exit.
   - **Who can pass each door:** public, staff only, or can be locked. **All public, none lockable** answers every unanswered door at once; then change the exceptions. "Staff only" is Gordium's reading of Iwo's deck, not the code's wording.
   - **For each room a way out crosses:** can it be locked, and may a way out pass through it.

   A room **connects** when it reaches a confirmed exit through doors its people can pass and rooms a way out may cross. A way never counts through a kitchen, storage room, closet, elevator, another dwelling unit, or (from a home) a bedroom or bathroom, whatever is answered: it is ruled out, or (where the code has an exception this version doesn't check, or Gordium can't tell which dwelling a room belongs to) left as "needs input". "A way out may pass through it: Yes" is given for the rooms the question names and counts for no other room. Rooms joined by a room separation line count as open to each other only once you say so. Locks the code allows aren't checked: answer "Can be locked" only for a lock that can stop people leaving. A corridor is crossed freely only once you say every room on it shares it; an answer is kept for the door or room it was given on (a copy is asked again), and an exit answer only while the door still leads where it did. Step 07 is never done before step 01. Anything unanswered is "needs input", never a pass. An open room's ways are drawn on the plan (green: counts; amber: something to answer; grey with a red cross: ruled out) with every door's number; **Whole floor** shows every room's. The lines show which doors a way uses; they are not measured paths. This is a preview, not part of the model.

Clicking a row shows its room in Revit. Selecting a room in Revit opens its row. If the panel says the model changed, click **Check again**.

## Safety rules

- Nothing is written without a click.
- Each click that writes is one undo, even when it covers many rooms.
- A room passes step 2 only with a confirmed use and an approved group the code allows. If you approve a group the code does not allow, the room is marked "Not allowed".
- Unclear rooms are asked about. So is any missing fact that could change the group.
- Where the code leaves the choice to a person, the room stays open for review, even after you approve a group.
- If the model changes while a click is being worked out, nothing is written.
- In step 4 a wall or floor passes only when a rating is typed on its type, Gordium can read it, and it is at least what the code requires, and the same holds for every door in the wall.

## What is written into the model

The first click that confirms, answers or approves adds six text parameters to the project.

| Mark | Kept on | Holds |
|---|---|---|
| `Gordium: Room use` | Room | The confirmed use |
| `Gordium: Group facts` | Room and Project Information | Your answers to the questions |
| `Gordium: Occupancy group` | Room | The approved group |
| `Gordium: Not rooms` | Project Information | Spaces you said are not rooms |
| `Gordium: Mixed use` | Project Information | Each story's saved mixed-use approach, main group, story number (with the basement tests ticked for a floor given as 0) and stated floor area; or that a floor has no occupied rooms in the finished building |
| `Gordium: Fire protection` | Project Information | Step 4's answers: the rooms marked as Table 509.1's and their rows, whether each has sprinklers, which walls and floors are the edge of a dwelling or sleeping unit, and which rooms beside a home are garages |
| `Gordium: Connect rooms` | Door and Room | Step 7's answers: on a door, whether it is an exit and who can pass it; on a room, whether it can be locked and whether a way out may pass through it |

Approving a group also fills in the room's own **Occupancy** field, if it is blank or holds the last approved group. Other text there is left alone. Revit may not let the field be filled in for rooms in repeated groups or key schedules. The approval is still kept, and the panel says how many rooms were affected.

**Make the schedule** (step 5) adds three more parameters to rooms, which Gordium's schedule shows and **Update the schedule** keeps up to date: `Gordium: Occupant function` and `Gordium: Occupant factor` (text) and `Gordium: Occupant load` (a whole number, blank while a room has no count). **Make the schedule** also adds the schedule itself. Where the project has its own occupant schedule, only the count column's own parameter is written, and only where it is blank or lower.

**Place room** adds a Room to the model.

In step 4, picking a type from a wall's or door's drop-down changes that wall's or door's type in the model. Picking a type where there is only a room separation line places a wall of that type along it, up to the next level, and removes the line. Each pick is one undo (Ctrl+Z).

## Folders

| Path | Contents |
|---|---|
| `src\` | The panel: `DocPane.cs` (the pane; step 4's page is `FirePage.cs`), `RoomRead.cs` (what is read from the model; step 4's walls, floors and doors are `FireRead.cs`), `DocJob.cs` (writes, one undo per click; step 4's type changes are `FireJob.cs`), `DocMarks.cs` (the marks), `DocPaneOccupants.cs` and `Occupants.cs` (step 5: its page; its schedule found, made and written), `Checker.cs` (the Python checker, kept running) |
| `src\DocPane.Connect.cs`, `ConnectRead.cs`, `RoutePreview.cs` | Step 7: its page, the doors and what they join as read from the model, and the routes drawn over the plan |
| `src\gordium_look\` | Copies of Gordium's pane look (colours, fonts, styles), so the two panels look alike |
| `tools\pane_render\` | Draws the pane off-screen from a sample read, with no Revit (`render.sh <script.json> <out dir> [python.exe]`; the Python given, else `GORDIUM_PYTHON`, else this repo's `.venv`) |
| `tools\plan_check\` | Tests which rooms stand side by side (`src\PlanRoom.cs`), with no Revit: `dotnet run` in that folder |
