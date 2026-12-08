using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace SailorLocust
{
    /// <summary>
    /// The fleet sheet, for the server's admins: every boat with a locust at the helm, on the water or out of sight,
    /// grouped by line, a page at a time on the left; on the right the boat chosen, its orders on one line (stops split
    /// by |, a wait after ;) with a button for every dock and buoy to add, and buttons to give the orders to that boat or
    /// to its whole line, to set sail, drop anchor or go to it. The list is the one the server sends its admins every
    /// few seconds (the same that draws the boats on the map); Refresh reads the latest.
    /// </summary>
    public class GuiDialogFleet : GuiDialog
    {
        public static GuiDialogFleet Current;
        const int PageRows = 12, StopCols = 2, StopRows = 6;
        int first, stopFirst;
        string selectedId;
        string typed;

        public override string ToggleKeyCombinationCode { get { return null; } }

        public GuiDialogFleet(ICoreClientAPI capi) : base(capi) { Compose(); }

        static FleetPacket Packet { get { return FleetMapLayer.Latest; } }

        static int Count(FleetPacket p)
        {
            if (p?.Ids == null || p.Titles == null || p.OrdersTexts == null) return 0;
            return Math.Min(p.Ids.Count, Math.Min(p.Titles.Count, p.OrdersTexts.Count));
        }

        static string LineAt(FleetPacket p, int i) { return p.Lines != null && i < p.Lines.Count ? p.Lines[i] : ""; }

        static string OneLine(string orders) { return (orders ?? "").Replace("\r", "").Replace("\n", " | "); }

        /// <summary>The boats in the order shown: by line, then by name.</summary>
        static List<int> Sorted(FleetPacket p)
        {
            var order = new List<int>();
            for (int i = 0; i < Count(p); i++) order.Add(i);
            order.Sort((a, b) =>
            {
                int c = string.Compare(LineAt(p, a), LineAt(p, b), StringComparison.OrdinalIgnoreCase);
                return c != 0 ? c : string.Compare(p.Titles[a], p.Titles[b], StringComparison.OrdinalIgnoreCase);
            });
            return order;
        }

        void Compose()
        {
            const int L = 380, R = 400, RW = 440, W = R + RW, H = 540;
            var all = new List<ElementBounds>();
            var build = new List<Action<GuiComposer>>();
            System.Func<double, double, double, double, ElementBounds> at = (x, y, w, h) => { ElementBounds b = ElementBounds.Fixed(x, y, w, h); all.Add(b); return b; };
            CairoFont small = CairoFont.WhiteSmallText(), detail = CairoFont.WhiteDetailText(), big = CairoFont.WhiteSmallishText();

            FleetPacket p = Packet;
            int n = Count(p);
            List<int> order = Sorted(p);
            int sel = -1;
            for (int k = 0; k < order.Count; k++) if (p.Ids[order[k]] == selectedId) { sel = order[k]; break; }
            if (sel < 0 && order.Count > 0) { sel = order[0]; selectedId = p.Ids[sel]; typed = null; }
            int selPos = sel < 0 ? -1 : order.IndexOf(sel);
            if (selPos >= 0 && (selPos < first || selPos >= first + PageRows)) first = selPos / PageRows * PageRows;
            if (first >= n) first = Math.Max(0, (n - 1) / PageRows * PageRows);

            double top = 30;
            ElementBounds leftBox = at(0, top, L, H), rightBox = at(R, top, RW, H);
            build.Add(c => c.AddInset(leftBox, 2));
            build.Add(c => c.AddInset(rightBox, 2));

            // ---- left: the boats, by line
            bool paged = n > PageRows;
            string heading = p == null ? "No fleet yet" : n + " boat(s) with a locust at the helm";
            ElementBounds head = at(10, top + 8, paged ? L - 110 : L - 20, 22);
            build.Add(c => c.AddStaticText(heading, small, head));
            if (paged)
            {
                ElementBounds prev = at(L - 96, top + 4, 40, 26), next = at(L - 52, top + 4, 40, 26);
                build.Add(c => c.AddSmallButton("<", () => { first = Math.Max(0, first - PageRows); selectedId = null; Compose(); return true; }, prev));
                build.Add(c => c.AddSmallButton(">", () => { if (first + PageRows < Count(Packet)) first += PageRows; selectedId = null; Compose(); return true; }, next));
            }
            double y = top + 36;
            if (p == null)
            {
                ElementBounds none = at(10, y, L - 20, 90);
                build.Add(c => c.AddStaticText("The server sends the fleet to its admins every few seconds. Wait a moment and press Refresh.", detail, none));
            }
            string lastLine = null;
            for (int k = first; k < order.Count && k < first + PageRows; k++)
            {
                int i = order[k];
                string line = LineAt(p, i);
                if (line != lastLine)
                {
                    int onLine = 0;
                    foreach (int j in order) if (LineAt(p, j) == line) onLine++;
                    string lineHead = (string.IsNullOrEmpty(line) ? "no line" : line) + "  (" + onLine + ")";
                    ElementBounds lh = at(10, y, L - 20, 20);
                    build.Add(c => c.AddStaticText(lineHead, detail, lh));
                    y += 22;
                    lastLine = line;
                }
                bool running = p.Running != null && i < p.Running.Count && p.Running[i];
                bool unseen = p.Unseen != null && i < p.Unseen.Count && p.Unseen[i];
                string text = p.Titles[i] + (running ? (unseen ? "  (out of sight)" : "") : "  (anchored)");
                string id = p.Ids[i];
                ElementBounds b = at(10, y, L - 20, 26);
                build.Add(c => c.AddToggleButton(text, small, on => { selectedId = id; typed = null; Compose(); }, b, "boat" + i));
                y += 30;
            }

            // ---- right: the boat chosen
            if (sel >= 0)
            {
                string line = LineAt(p, sel);
                int onLine = 0;
                foreach (int j in order) if (LineAt(p, j) == line) onLine++;
                string detailText = (p.Details != null && sel < p.Details.Count ? p.Details[sel] : "")
                    + (p.Xs != null && sel < p.Xs.Count && p.Zs != null && sel < p.Zs.Count ? "\nAt " + (int)p.Xs[sel] + " / " + (int)p.Zs[sel] : "")
                    + "\nLine: " + (string.IsNullOrEmpty(line) ? "none" : line) + ", " + onLine + " boat(s)";
                ElementBounds name = at(R + 12, top + 10, RW - 24, 28);
                build.Add(c => c.AddStaticText(p.Titles[sel], big, name));
                ElementBounds what = at(R + 12, top + 40, RW - 24, 66);
                build.Add(c => c.AddStaticText(detailText, detail, what));
                ElementBounds label = at(R + 12, top + 110, RW - 24, 20);
                build.Add(c => c.AddStaticText("Orders: stops split by |, a wait in seconds after ;", detail, label));
                ElementBounds input = at(R + 12, top + 132, RW - 24, 30);
                build.Add(c => c.AddTextInput(input, t => typed = t, CairoFont.TextInput(), "orders"));

                // the docks and buoys, to add without typing
                List<string> names = p.StopNames ?? new List<string>();
                int perPage = StopCols * StopRows;
                if (stopFirst >= names.Count) stopFirst = 0;
                ElementBounds addLabel = at(R + 12, top + 172, 160, 20);
                build.Add(c => c.AddStaticText("Add a stop:", detail, addLabel));
                ElementBounds removeLast = at(R + RW - 12 - 150, top + 168, 150, 24);
                build.Add(c => c.AddSmallButton("Remove the last", RemoveLast, removeLast));
                if (names.Count > perPage)
                {
                    ElementBounds sp = at(R + 180, top + 168, 36, 24), sn = at(R + 222, top + 168, 36, 24);
                    build.Add(c => c.AddSmallButton("<", () => { stopFirst = Math.Max(0, stopFirst - perPage); Compose(); return true; }, sp));
                    build.Add(c => c.AddSmallButton(">", () => { if (stopFirst + perPage < (Packet?.StopNames?.Count ?? 0)) stopFirst += perPage; Compose(); return true; }, sn));
                }
                double colW = (RW - 24 - 8) / (double)StopCols;
                for (int k = stopFirst; k < names.Count && k < stopFirst + perPage; k++)
                {
                    string stopName = names[k];
                    int slot = k - stopFirst;
                    ElementBounds sb = at(R + 12 + (slot % StopCols) * (colW + 8), top + 198 + (slot / StopCols) * 30, colW, 26);
                    build.Add(c => c.AddSmallButton(stopName, () => AddStop(stopName), sb));
                }

                double by = top + 386;
                double half = (RW - 24 - 8) / 2.0;
                ElementBounds apply = at(R + 12, by, half, 30), applyLine = at(R + 20 + half, by, half, 30);
                build.Add(c => c.AddSmallButton("Give to this boat", () => Ask(FleetAdminPacket.SetOrders), apply));
                build.Add(c => c.AddSmallButton("Give to the whole line", () => Ask(FleetAdminPacket.SetLineOrders), applyLine));
                double third = (RW - 24 - 16) / 3.0;
                ElementBounds start = at(R + 12, by + 40, third, 30), stop = at(R + 20 + third, by + 40, third, 30), go = at(R + 28 + 2 * third, by + 40, third, 30);
                build.Add(c => c.AddSmallButton("Set sail", () => Ask(FleetAdminPacket.Start), start));
                build.Add(c => c.AddSmallButton("Drop anchor", () => Ask(FleetAdminPacket.Stop), stop));
                build.Add(c => c.AddSmallButton("Go to it", () => Ask(FleetAdminPacket.GoTo), go));
                ElementBounds note = at(R + 12, by + 80, RW - 24, 64);
                build.Add(c => c.AddStaticText("The whole line: every boat whose route has the same docks. Each keeps the stop it is bound for. Out of sight a boat takes orders where it is; to set sail or drop anchor go to it first. The server answers in the chat.", detail, note));
            }
            else
            {
                ElementBounds none = at(R + 12, top + 10, RW - 24, 60);
                build.Add(c => c.AddStaticText(n == 0 ? "No boat with a locust at the helm." : "Choose a boat on the left.", big, none));
            }

            // ---- below
            double fy = top + H + 12;
            ElementBounds refresh = at(0, fy, 160, 30), close = at(W - 160, fy, 160, 30);
            build.Add(c => c.AddSmallButton("Refresh", () => { typed = null; Compose(); return true; }, refresh));
            build.Add(c => c.AddSmallButton("Close", () => TryClose(), close));

            ElementBounds bg = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
            bg.BothSizing = ElementSizing.FitToChildren;
            bg.WithChildren(all.ToArray());
            ElementBounds dialog = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle);
            SingleComposer?.Dispose();
            GuiComposer composer = capi.Gui.CreateCompo("sailorlocust-fleet", dialog)
                .AddShadedDialogBG(bg)
                .AddDialogTitleBar("Sailor Locust: the fleet", () => TryClose())
                .BeginChildElements(bg);
            foreach (Action<GuiComposer> step in build) step(composer);
            SingleComposer = composer.EndChildElements().Compose();
            for (int k = first; k < order.Count && k < first + PageRows; k++) SingleComposer.GetToggleButton("boat" + order[k])?.SetValue(order[k] == sel);
            if (sel >= 0) SingleComposer.GetTextInput("orders")?.SetValue(typed ?? OneLine(p.OrdersTexts[sel]));
        }

        string CurrentText() { return (SingleComposer?.GetTextInput("orders")?.GetText() ?? typed ?? "").Trim(); }

        void SetText(string text)
        {
            typed = text;
            SingleComposer?.GetTextInput("orders")?.SetValue(text);
        }

        bool AddStop(string name)
        {
            string cur = CurrentText();
            SetText(cur.Length == 0 ? name : cur + " | " + name);
            return true;
        }

        bool RemoveLast()
        {
            string cur = CurrentText();
            int cut = cur.LastIndexOf('|');
            SetText(cut < 0 ? "" : cur.Substring(0, cut).TrimEnd());
            return true;
        }

        bool Ask(int action)
        {
            FleetPacket p = Packet;
            int sel = -1;
            for (int i = 0; i < Count(p); i++) if (p.Ids[i] == selectedId) { sel = i; break; }
            if (sel < 0) { capi.ShowChatMessage("[Sailor Locust] That boat is not in the list any more: press Refresh."); return true; }
            if (RouteShare.ClientNet == null) { capi.ShowChatMessage("[Sailor Locust] Not connected to the server's Sailor Locust."); return true; }
            RouteShare.ClientNet.SendPacket(new FleetAdminPacket { Id = p.Ids[sel], Orders = CurrentText(), Action = action });
            // the server sends the fleet again at once: read it a moment later
            if (action == FleetAdminPacket.SetOrders || action == FleetAdminPacket.SetLineOrders) typed = null;
            capi.Event.RegisterCallback(_ => { if (IsOpened()) Compose(); }, 800);
            return true;
        }

        public override void OnGuiOpened()
        {
            base.OnGuiOpened();
            Current = this;
        }

        public override void OnGuiClosed()
        {
            base.OnGuiClosed();
            if (Current == this) Current = null;
        }
    }
}
