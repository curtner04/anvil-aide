using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Game;
using AnvilAide.Vision;

namespace AnvilAide.Tasks
{
    /// <summary>
    /// Clan activity (DESIGN section 11): reads the clan member list and keeps each member's last-active time and power trend in
    /// <see cref="ClanHistory"/> (history file "clan/&lt;yyyy-MM&gt;"). Live since 2026-11-05 (the owner joined EmberHold):
    /// <list type="bullet">
    /// <item>the navigator goes Home -> clan icon -> <see cref="ScreenId.ClanMembers"/> (the page may open on another tab: its Members tab is
    /// tapped); the "Join a Clan" window means "not in a clan" (<see cref="Blocker.NotInClan"/>): NothingToDo with a 12 hour recheck;</item>
    /// <item>the page is read through <see cref="Readers.ClanMembers"/> (name, role, power, last-active line of every visible row), then the game is
    /// ALWAYS taken back to Home through the clan slot's verified red X, whether the read worked or not. Nothing on the page is ever tapped:
    /// not a row, the gear, the announcement buttons, a Rally button or a tab other than Members;</item>
    /// <item>a long list is scrolled (0.3.10, live captures 2026-11-15 in research\live-w15: 11 members, about 7 on a page): slow drags through
    /// the plain middle of the cards (<see cref="Catalog.ClanMembers.List"/>, never a tap) until the end of the list shows, every member is read, or a
    /// drag moves nothing. The pages are put together by <see cref="Readers.MergeClanPages"/>. A scan that still misses members says so and
    /// never marks anybody as gone.</item>
    /// </list>
    /// </summary>
    public sealed class ClanTask : BattleTaskBase
    {
        /// <summary>The note written when the member list could not be read at all. Kept for stored data; the page is closed again either way.</summary>
        public const string NeedsCaptureNote = "clan member list needs a capture";

        /// <summary>How often a player who is not in a clan is re-checked.</summary>
        public static readonly TimeSpan NotInClanRecheck = TimeSpan.FromHours(12);

        /// <summary>How soon an unreadable member list is tried again.</summary>
        public static readonly TimeSpan UnreadableRetry = TimeSpan.FromHours(6);

        /// <summary>Reads of the page before giving up (the list can still be loading when the page first shows).</summary>
        const int ReadAttempts = 3;

        /// <summary>Pages of the member list before giving up (a page shows about 7 of up to 50 members and a drag moves about 3.5).</summary>
        public const int MaxPages = 16;

        /// <summary>One slow drag of the member list: from y 1450 up 400 px in 1.5 s (live 2026-11-15: it moved the list about 515 px).</summary>
        public const int PageDrag = 400, PageStartY = 1450, DragMs = 1500;

        /// <summary>A partial scan of several pages (the list did not reach its end). Starts with "partial" like <see cref="ClanHistory.PartialNote"/>.</summary>
        public const string PartialPagesNote = "partial: the member list was not read to its end";

        public override string Id { get { return TaskIds.Clan; } }
        public override string Name { get { return "Clan activity"; } }

        public override bool IsEnabled(AutomationSettings settings)
        {
            return settings != null && settings.Clan != null && settings.Clan.Enabled;
        }

        /// <summary>Test seam: reads the member list from a frame. Null = <see cref="Readers.ClanMembers"/>.</summary>
        public Func<Frame, IOcr, ClanMembersInfo> MembersReader;

        protected override TaskOutcome RunCore(TaskContext ctx)
        {
            ClanOptions opt = ctx.Settings.Clan;
            DateTime now = ctx.Clock.UtcNow;
            ClanSnapshot known = ctx.Knowledge.Clan;

            NavResult nav = BattleSupport.Go(ctx, Id, ScreenId.ClanMembers);
            if (nav.Blocker == Blocker.NotInClan)
            {
                BattleSupport.TryHome(ctx, Id);   // closes the Join a Clan window with its own verified X
                ctx.Knowledge.Clan = new ClanSnapshot { ScannedUtc = now, Note = "Not in a clan" };
                return TaskOutcome.Nothing("Not in a clan (the Join a Clan window opened). Will look again in " + (int)NotInClanRecheck.TotalHours + " hours.", now + NotInClanRecheck);
            }
            if (!nav.Arrived)
            {
                // Stopped somewhere on the way: when that is a clan page (a failed tab tap, a refusal), try to leave it through its X.
                // (The clan page opens on the tab used last, so after the Clan war task it opens on War: its popups are left the same way.)
                if (nav.Screen == ScreenId.ClanMembers || nav.Screen == ScreenId.ClanOtherTab || nav.Screen == ScreenId.ClanRallies || nav.Screen == ScreenId.ClanJoin
                    || nav.Screen == ScreenId.ClanWar || nav.Screen == ScreenId.WarResults || nav.Screen == ScreenId.WarDay || nav.Screen == ScreenId.WarRewards) BattleSupport.TryHome(ctx, Id);
                return TaskHelpers.NavFailure(ctx, nav, "the clan member list");
            }

            // ---- read (the list may still be loading on the first look)
            ClanMembersInfo info = null;
            Frame frame = null;
            for (int attempt = 0; attempt < ReadAttempts; attempt++)
            {
                if (attempt > 0) { TaskHelpers.Pause(ctx, 700); if (BattleSupport.IsCancelled(ctx)) break; }
                frame = ctx.Input.Capture();
                info = (MembersReader ?? Readers.ClanMembers)(frame, ctx.Ocr);
                if (info != null && info.Confidence >= 0.5 && info.Rows.Count > 0) break;
            }

            // ---- the rest of a long list, page by page
            int pages = 1;
            string scrollNote = null;
            bool gap = false;
            if (info != null && info.Confidence >= 0.5 && info.Rows.Count > 0)
                info = ReadOtherPages(ctx, info, frame, out pages, out scrollNote, out gap);

            // ---- always leave the page, through the verified X
            NavResult home = BattleSupport.Go(ctx, Id, ScreenId.Home);
            string stuck = home.Arrived ? "" : " The clan page could not be closed by itself (" + home.Why + "): close it with the clan icon's red X.";

            if (info == null || info.Confidence < 0.5 || info.Rows.Count == 0)
            {
                string file = BattleSupport.SaveFrame(ctx, frame, "clan-members-unreadable");
                string why = info == null ? "no reading" : string.Join("; ", info.Notes);
                if (known == null || known.Members == null || known.Members.Count == 0)
                    ctx.Knowledge.Clan = new ClanSnapshot { ScannedUtc = now, Note = NeedsCaptureNote };
                string text = "The clan member list could not be read" + (why.Length > 0 ? " (" + why + ")" : "") + "." + stuck;
                if (file != null) ctx.Warn(text + " Saved " + file);
                return new TaskOutcome { Status = TaskStatus.Attention, Summary = text, Attention = text, NextDueUtc = now + UnreadableRetry, DiagnosticFile = file, Detail = why };
            }
            TaskOutcome done = Record(ctx, opt, info, now, pages, scrollNote, gap);
            if (stuck.Length > 0 && done.Ok) { done.Status = TaskStatus.Attention; done.Attention = (done.Summary + stuck).Trim(); done.Summary = done.Attention; }
            return done;
        }

        /// <summary>
        /// Scrolls the member list with slow drags and reads each page until a page shows the end of the list, a drag moves nothing, a page cannot be
        /// read, or <see cref="MaxPages"/>. The number of rows read never ends it: a member read twice under two spellings would make the count look
        /// complete while a real member was never read (review 0.3.10). Returns the pages put together. <paramref name="note"/> says why reading
        /// stopped early or what went wrong (null when nothing did); <paramref name="gap"/> is true when some members may have been skipped (a page
        /// shared no member with the pages before it), which keeps the scan partial even when the end of the list was seen.
        /// </summary>
        ClanMembersInfo ReadOtherPages(TaskContext ctx, ClanMembersInfo firstPage, Frame firstFrame, out int pages, out string note, out bool gap)
        {
            pages = 1; gap = false;
            var notes = new List<string>();
            var read = new List<ClanMembersInfo> { firstPage };
            ClanMembersInfo merged = Readers.MergeClanPages(read);
            Frame shown = firstFrame;
            int drag = PageDrag;
            while (!merged.ReachedEnd && pages < MaxPages)
            {
                if (BattleSupport.IsCancelled(ctx)) { notes.Add("cancelled"); break; }
                InputResult d = ctx.Input.DragCorridor(Catalog.ClanMembers.List, -drag, DragMs, ScreenId.ClanMembers, Id, PageStartY);
                if (!d.Ok) { notes.Add("the member list could not be scrolled (" + d.Reason + ")"); break; }
                if (!d.Sent) break;   // dry run: nothing moves
                TaskHelpers.Pause(ctx, 700);
                Frame next = TaskHelpers.WaitStable(ctx, 2500, 300);
                if (next == null) break;
                if (TaskHelpers.Difference(shown, next) < 0.004)
                {
                    // The drag moved nothing: the list is at its end. A list that ends with its last card exactly at the bottom of the viewport shows
                    // no white strip below it (13 members, live 2026-11-16/17: every scan read all 13 and still called itself partial), so this is
                    // the end too. It counts only when the header's member count was read: Record then still calls the scan partial unless the
                    // rows add up to that count, so a drag the game swallowed can never make a short read look whole.
                    if (merged.MemberCount.HasValue) merged.ReachedEnd = true;
                    break;
                }
                ClanMembersInfo page = (MembersReader ?? Readers.ClanMembers)(next, ctx.Ocr);
                if (page == null || page.Confidence < 0.5 || page.Rows.Count == 0) { notes.Add("a page of the member list could not be read"); break; }
                int before = merged.Rows.Count;
                read.Add(page);
                pages++;
                ClanMembersInfo grown = Readers.MergeClanPages(read);
                bool overlap = page.Rows.Any(r => merged.Rows.Any(m => string.Equals(m.Name, r.Name, StringComparison.OrdinalIgnoreCase)));
                merged = grown;
                shown = next;
                if (merged.Rows.Count == before && !page.ReachedEnd) break;   // nothing new and not the end: the list does not move on
                // a page that shares no member with the pages before may have jumped past some: drag less from now on
                if (!overlap) { gap = true; if (!notes.Contains(JumpNote)) notes.Add(JumpNote); drag = Math.Max(200, drag * 6 / 10); }
            }
            note = notes.Count == 0 ? null : string.Join("; ", notes);
            return merged;
        }

        const string JumpNote = "a drag may have jumped past some members";

        TaskOutcome Record(TaskContext ctx, ClanOptions opt, ClanMembersInfo info, DateTime now, int pages = 1, string scrollNote = null, bool gap = false)
        {
            var snapshot = new ClanSnapshot { ScannedUtc = now, ClanName = info.ClanName };
            string own = ctx.Knowledge.OwnCard == null ? null : ctx.Knowledge.OwnCard.Name;
            foreach (ClanMemberRow row in info.Rows)
            {
                if (row == null || string.IsNullOrWhiteSpace(row.Name)) continue;
                string name = row.Name.Trim();
                // The own row is read from the same picture as every name, and Windows OCR turns an o into a 0 now and then ("Corvo58" as
                // "Corv058"): the name read cleanly from the own profile card wins when it is a near match.
                if (row.IsSelf && !string.IsNullOrWhiteSpace(own) && Fuzzy.Whole(name, own) <= Math.Max(1, own.Length / 4)) name = own.Trim();
                snapshot.Members.Add(new ClanMember
                {
                    Name = name, Role = row.Role, Power = row.Power ?? 0,
                    // the own row prints no last-active line: it is the account that is signed in right now
                    LastActiveText = row.IsSelf ? ClanHistory.SelfText : row.LastActiveText,
                    LastSeenUtc = ClanHistory.LastSeenFromText(now, row.IsSelf ? ClanHistory.SelfText : row.LastActiveText)
                });
            }
            if (snapshot.Members.Count == 0) return TaskOutcome.Fail("The clan member list had no readable names.");
            // A scan that does not hold the whole list says so and never marks anybody as gone.
            // Whole only when the end of the list was seen with no member possibly skipped, and the rows add up to the header's count. More rows than the
            // header counts means a member was read twice under two spellings, so another may be missing: partial, so nobody is called gone.
            bool countOff = info.MemberCount.HasValue && snapshot.Members.Count != info.MemberCount.Value;
            bool partial = !info.ReachedEnd || gap || countOff;
            if (partial) snapshot.Note = pages > 1 ? PartialPagesNote : ClanHistory.PartialNote;

            ClanHistory.Save(ctx.History, snapshot);
            ClanHistory history = ctx.History != null ? ClanHistory.Load(ctx.History, now) : new ClanHistory();
            history.Add(snapshot);   // a no-op when it was read back from the history
            ClanSnapshot merged = history.ToMergedSnapshot() ?? snapshot;
            ctx.Knowledge.Clan = merged;

            List<ClanMemberHistory> inactive = history.Inactive(now, opt.InactiveDays);
            string names = string.Join(", ", inactive.Take(6).Select(m => m.Name)) + (inactive.Count > 6 ? ", ..." : "");
            string missing = info.MemberCount.HasValue && snapshot.Members.Count < info.MemberCount.Value ? " of " + info.MemberCount.Value : "";
            int count = snapshot.Members.Count;
            string pagesText = pages > 1 ? pages + " pages, " : "";
            string reason = !partial ? null
                : pages == 1 && (!info.ReachedEnd || (info.MemberCount.HasValue && count < info.MemberCount.Value)) ? "first page only"
                : !info.ReachedEnd ? pages + " pages, the list was not read to its end"
                : info.MemberCount.HasValue && count > info.MemberCount.Value ? pagesText + "more rows than the clan has members: someone may have been read twice"
                : pagesText + "some members may be missing";
            string partialText = reason == null ? "" : " (" + reason + (scrollNote == null ? "" : ": " + scrollNote) + ")";
            string text = "Scanned " + snapshot.Members.Count + missing + " clan member(s)" + partialText + "; "
                + (inactive.Count == 0 ? "nobody is inactive for " + opt.InactiveDays.ToString("0.#", CultureInfo.InvariantCulture) + "+ days." : inactive.Count + " inactive for " + opt.InactiveDays.ToString("0.#", CultureInfo.InvariantCulture) + "+ days: " + names + ".");
            return TaskOutcome.Done(text, now.AddHours(Math.Max(1, opt.ScanEveryHours)));
        }
    }
}
