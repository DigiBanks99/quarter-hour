# Quarter Hour

Turns calendar events and AI agent coding sessions into a timesheet: measured time, mapped to timesheet categories, described in words a reviewer understands.

## Activities and time

**Activity**:
Something that took time and can appear on a timesheet: a calendar event, a block of agent work or a manual entry.
_Avoid_: Event (reserved for calendar events), item

**Agent session**:
One conversation with an AI coding agent, from its first message to its last.
_Avoid_: Chat, run, conversation

**Block**:
An unbroken stretch of one agent session's activity, ended by a pause longer than the idle gap. Each block is one agent activity.
_Avoid_: Chunk, segment, burst

**Entry**:
Any activities of one day (agent blocks, manual entries and calendar events, whatever their project or category) that the user grouped to log as one timesheet line, rounded on its own and described by the titles they tick or in their own words. Its category and location are those of the activity it was made on (the drop target) and stay with it until changed; every member stays in it. An entry that mixes clients or mappings, mixes categories or includes a calendar event shows an amber warning, which one click dismisses until a new kind of mix appears.
_Avoid_: Group (reserved for mapping), bundle, merge

**Manual entry**:
Time the user adds by hand because no source saw it.
_Avoid_: Custom entry, adjustment

## Mapping

**Group**:
Activities the mapping board treats as one: a meeting series, or all agent work in one project.
_Avoid_: Bucket, cluster

**Mapping**:
The link from a group (or a rule's match) to a timesheet category, or to "not relevant".
_Avoid_: Assignment (reserved for attribution), classification

**Project**:
The repository (or folder) an agent session worked in, as identified by its repository name.
_Avoid_: Repo (when meaning the timesheet concept), workspace

**Counted as**:
The project an agent session's time goes to. A session whose attributed commits and pull requests all belong to one project other than the one it ran in counts as that project; any other session counts as the project it ran in. The user can choose a project for a session (on every day it spans) or go back to the automatic rule. The counted-as project decides the session's line, mapping and category; the project it ran in is kept for display, as "ran in X · counted as Y".
_Avoid_: Reassigned, moved (reserved for candidates)

**Friendly name**:
The name the user gives a project for timesheets, such as "Concierge" for `concierge-api`. Several projects may share one friendly name.
_Avoid_: Alias, display name, nickname

## Work evidence

**Candidate**:
A commit or pull request the user authored in a project during the period, which might describe the work of some block.
_Avoid_: Match, hit

**Claim**:
Evidence in an agent session's transcript that the session itself made a particular commit or raised a particular pull request.
_Avoid_: Proof, link, tag

**Attribution**:
The decision that a candidate describes a particular block's work. Claimed candidates are attributed to the claiming block, whatever folder the session ran in; others by time, to a block that touched the candidate's project. The user may attach a candidate to any block, entry or manual entry of the period, or mark it not relevant (and restore it), on the Day page, and that choice wins. An attached candidate only adds its subject to that item's description, never time.
_Avoid_: Assignment, mapping (reserved for categories)

**Touched**:
A block touched a project when its own project is that one (or shares its friendly name), or when its session claimed a commit or pull request in that project on the day. Only blocks that touched a candidate's project can take it by time.
_Avoid_: Visited, worked on

**Orphan**:
A candidate that no block can be attributed. An orphan never creates time on its own; the user may turn it into a manual entry. Orphans wait in the Day page's tray, from the day they were made and the morning after.
_Avoid_: Stray, unassigned commit
