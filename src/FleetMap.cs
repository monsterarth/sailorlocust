using System;
using System.Collections.Generic;
using System.Text;
using ProtoBuf;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace SailorLocust
{
    /// <summary>Every boat under orders, for the admins' map: where it is and a line about it.</summary>
    [ProtoContract(ImplicitFields = ImplicitFields.AllPublic)]
    public class FleetPacket
    {
        public List<double> Xs = new List<double>();
        public List<double> Zs = new List<double>();
        public List<string> Titles = new List<string>();
        public List<string> Details = new List<string>();
        /// <summary>Sailing out of sight (by time, not in the world) rather than on the water.</summary>
        public List<bool> Unseen = new List<bool>();
        /// <summary>For the admins' fleet sheet: which boat, its orders (one stop a line), and whether it sails.</summary>
        public List<string> Ids = new List<string>();
        public List<string> OrdersTexts = new List<string>();
        public List<bool> Running = new List<bool>();
        /// <summary>Each boat's line, named after the docks of its route ("Capital / West > West Port").</summary>
        public List<string> Lines = new List<string>();
        /// <summary>Every dock and buoy a route can name (one list for the packet), for the sheet's stop buttons.</summary>
        public List<string> StopNames = new List<string>();
    }

    /// <summary>An admin's request from the fleet sheet, for one boat: new orders, set sail, drop anchor, or go to it.</summary>
    [ProtoContract(ImplicitFields = ImplicitFields.AllPublic)]
    public class FleetAdminPacket
    {
        public string Id;
        public string Orders;
        public int Action;
        public const int SetOrders = 0, Start = 1, Stop = 2, GoTo = 3, SetLineOrders = 4;
    }

    /// <summary>One boat under orders, on the water or out of sight, as the admin tools show it.</summary>
    public class ShipView
    {
        public double X, Z;
        public string Boat, Owner, Next, Status;
        public bool Unseen;
        public string Id, OrdersText = "", Line = "";
        public bool Running = true;

        public string Title { get { return Boat + (string.IsNullOrEmpty(Id) ? "" : " #" + (Id.Length > 4 ? Id.Substring(0, 4) : Id)) + (string.IsNullOrEmpty(Owner) ? "" : " (" + Owner + ")"); } }
        public string Detail { get { return (Unseen ? "out of sight" : "on the water") + ", to " + (Next ?? "?") + (string.IsNullOrEmpty(Status) ? "" : ": " + Status); } }
    }

    /// <summary>
    /// Where the boats under orders are, for the server's admins (those who may run /sailor): the list for the
    /// command, and a packet every few seconds to their game, which draws the boats on its world map.
    /// </summary>
    public class FleetWatch
    {
        readonly SailorLocustSystem system;
        readonly ICoreServerAPI sapi;
        IServerNetworkChannel channel;
        public const double EverySeconds = 4;

        public FleetWatch(SailorLocustSystem system) { this.system = system; sapi = system.sapi; }

        public void Start(IServerNetworkChannel channel)
        {
            this.channel = channel;
            sapi.Event.RegisterGameTickListener(_ => Send(), (int)(EverySeconds * 1000), 2000);
        }

        public static bool IsAdmin(IServerPlayer player) { return player != null && player.HasPrivilege(Privilege.controlserver); }

        public List<ShipView> All()
        {
            var list = new List<ShipView>();
            // on the water: every locust at a helm, sailing or at anchor (so the fleet sheet can give orders to a new one)
            foreach (Entity e in sapi.World.LoadedEntities.Values)
            {
                if (!(e is EntitySailorLocust locust) || !e.Alive || locust.Pilot == null) continue;
                Entity boat = locust.Boat;
                if (boat == null) continue;
                bool running = locust.Pilot.Running && locust.Pilot.Stops.Count > 0;
                names[IdOf(locust)] = boat.GetName();
                list.Add(new ShipView
                {
                    X = boat.Pos.X, Z = boat.Pos.Z, Boat = boat.GetName(),
                    Owner = OwnerName(locust.WatchedAttributes.GetString("ownerUid", "")),
                    Next = locust.Pilot.CurrentStop?.Name,
                    Status = running ? StatusText(locust.WatchedAttributes.GetString("status", "")) : "at anchor",
                    Id = IdOf(locust), OrdersText = locust.WatchedAttributes.GetString("orders", ""), Running = running,
                    Line = LineOf(locust.WatchedAttributes.GetString("orders", ""))
                });
            }
            foreach (VirtualShip ship in system.Fleet.Ships)
            {
                List<Stop> stops = Orders.Parse(ship.OrdersText);
                string next = stops.Count == 0 ? null : stops[((ship.StopIndex % stops.Count) + stops.Count) % stops.Count].Name;
                list.Add(new ShipView { X = ship.X, Z = ship.Z, Boat = NameOf(ship), Owner = OwnerName(ship.OwnerUid), Next = next, Status = ship.Status, Unseen = true, Id = ship.ShipId, OrdersText = ship.OrdersText ?? "", Line = LineOf(ship.OrdersText) });
            }
            return list;
        }

        /// <summary>
        /// A boat's line, named after the docks of its route, in the order sailed and starting from the first of them
        /// by name, so two boats of one line read the same whichever end they started from ("Capital / West > West Port").
        /// </summary>
        public string LineOf(string orders)
        {
            var docks = new List<string>();
            foreach (Stop s in Orders.Parse(orders))
            {
                Marker m = system.Markers.Find(s.Name, 0, 0);
                if (m == null || !m.Dock) continue;
                string name = MarkerRegistry.Norm(s.Name);
                if (docks.Count == 0 || !string.Equals(docks[docks.Count - 1], name, StringComparison.OrdinalIgnoreCase)) docks.Add(name);
            }
            while (docks.Count > 1 && string.Equals(docks[0], docks[docks.Count - 1], StringComparison.OrdinalIgnoreCase)) docks.RemoveAt(docks.Count - 1);
            if (docks.Count == 0) return "no line";
            int start = 0;
            for (int i = 1; i < docks.Count; i++) if (string.Compare(docks[i], docks[start], StringComparison.OrdinalIgnoreCase) < 0) start = i;
            var rotated = new List<string>();
            for (int i = 0; i < docks.Count; i++) rotated.Add(docks[(start + i) % docks.Count]);
            return string.Join(" > ", rotated);
        }

        /// <summary>Every dock and buoy a route can name: docks (and the ports of "Port / berth" docks) first, then the buoys of the route.</summary>
        List<string> StopNamesNow()
        {
            var docks = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            var buoys = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Marker m in system.Markers.All)
            {
                if (m.Role != Marker.RoleRoute || string.IsNullOrWhiteSpace(m.Name)) continue;
                if (m.Dock)
                {
                    docks.Add(MarkerRegistry.Norm(m.Name));
                    if (m.Name.IndexOf('/') >= 0) docks.Add(MarkerRegistry.PortOf(m.Name));
                }
                else buoys.Add(MarkerRegistry.Norm(m.Name));
            }
            var list = new List<string>(docks);
            list.AddRange(buoys);
            return list;
        }

        /// <summary>Two stop names for the same place: the same name, or a port and one of its berths ("Capital", "Capital / West").</summary>
        static bool Like(string a, string b)
        {
            if (MarkerRegistry.SameName(a, b)) return true;
            if ((a ?? "").IndexOf('/') >= 0 && (b ?? "").IndexOf('/') >= 0) return false;
            return MarkerRegistry.SamePort(a, b);
        }

        /// <summary>
        /// Where a boat on stop number index of its old orders is in the new ones: the same stop with the same one after it
        /// (a name can come twice in a round), else with the same one before it, else the same stop, else the same number.
        /// The pilot keeps only the number, so new orders written from another end would send it elsewhere without this.
        /// </summary>
        public static int MapStop(string oldOrders, int index, string newOrders)
        {
            List<Stop> a = Orders.Parse(oldOrders), b = Orders.Parse(newOrders);
            if (b.Count == 0) return 0;
            if (a.Count == 0) return 0;
            int i = ((index % a.Count) + a.Count) % a.Count;
            string now = a[i].Name, after = a[(i + 1) % a.Count].Name, before = a[(i - 1 + a.Count) % a.Count].Name;
            for (int j = 0; j < b.Count; j++) if (Like(b[j].Name, now) && Like(b[(j + 1) % b.Count].Name, after)) return j;
            for (int j = 0; j < b.Count; j++) if (Like(b[j].Name, now) && Like(b[(j - 1 + b.Count) % b.Count].Name, before)) return j;
            for (int j = 0; j < b.Count; j++) if (Like(b[j].Name, now)) return j;
            return Math.Min(i, b.Count - 1);
        }

        /// <summary>New orders for a locust on the water, keeping it on the stop it is bound for.</summary>
        public static void ApplyOrders(EntitySailorLocust locust, string text)
        {
            string old = locust.WatchedAttributes.GetString("orders", "");
            int index = locust.WatchedAttributes.GetInt("stopIndex");
            locust.SetOrders(text);
            locust.WatchedAttributes.SetInt("stopIndex", MapStop(old, index, text));
        }

        /// <summary>New orders for a boat out of sight, keeping it on the stop it is bound for.</summary>
        static void ApplyOrders(VirtualShip ship, string text)
        {
            int index = MapStop(ship.OrdersText, ship.StopIndex, text);
            ship.OrdersText = text; ship.Stops = null; ship.Route = null; ship.RouteFor = null;
            ship.StopIndex = index;
        }

        /// <summary>The name a boat goes by in the fleet sheet: its ship id once it has one, else its locust's entity id.</summary>
        static string IdOf(EntitySailorLocust locust)
        {
            string ship = locust.WatchedAttributes.GetString(OffscreenFleet.IdAttr, null);
            return string.IsNullOrEmpty(ship) ? "e" + locust.EntityId : ship;
        }

        /// <summary>An admin's request from the fleet sheet: new orders, set sail, drop anchor, or go to the boat.</summary>
        public void HandleAdmin(IServerPlayer player, FleetAdminPacket p)
        {
            if (!IsAdmin(player) || p == null || string.IsNullOrEmpty(p.Id)) return;
            EntitySailorLocust locust = null; VirtualShip ship = null;
            foreach (Entity e in sapi.World.LoadedEntities.Values) if (e is EntitySailorLocust l && l.Alive && l.Boat != null && IdOf(l) == p.Id) { locust = l; break; }
            if (locust == null) foreach (VirtualShip s in system.Fleet.Ships) if (s.ShipId == p.Id) { ship = s; break; }
            if (locust == null && ship == null) { Tell(player, "That boat is not there any more: press Refresh."); return; }
            string name = locust != null ? locust.Boat.GetName() : NameOf(ship);
            switch (p.Action)
            {
                case FleetAdminPacket.SetOrders:
                    string text = SailorCommands.OrdersText(p.Orders);
                    string problem = SailorCommands.CheckOrders(system, text);
                    if (problem != null) { Tell(player, problem); return; }
                    if (locust != null) ApplyOrders(locust, text); else ApplyOrders(ship, text);
                    Tell(player, name + ": " + text.Replace("\n", " | "));
                    break;
                case FleetAdminPacket.SetLineOrders:
                    {
                        string lineText = SailorCommands.OrdersText(p.Orders);
                        string lineProblem = SailorCommands.CheckOrders(system, lineText);
                        if (lineProblem != null) { Tell(player, lineProblem); return; }
                        string line = LineOf(locust != null ? locust.WatchedAttributes.GetString("orders", "") : ship.OrdersText);
                        if (line == "no line") { Tell(player, name + " has no line yet: give it orders with Give to this boat."); return; }
                        int given = 0;
                        foreach (Entity e in sapi.World.LoadedEntities.Values)
                        {
                            if (!(e is EntitySailorLocust l) || !l.Alive || l.Boat == null) continue;
                            if (LineOf(l.WatchedAttributes.GetString("orders", "")) != line) continue;
                            ApplyOrders(l, lineText); given++;
                        }
                        foreach (VirtualShip s in system.Fleet.Ships)
                        {
                            if (LineOf(s.OrdersText) != line) continue;
                            ApplyOrders(s, lineText); given++;
                        }
                        Tell(player, given + " boat(s) of the line " + line + ": " + lineText.Replace("\n", " | ") + " (each keeps the stop it is bound for)");
                    }
                    break;
                case FleetAdminPacket.Start:
                    if (locust == null) { Tell(player, name + " is out of sight, and so already sailing."); return; }
                    if (Orders.Parse(locust.WatchedAttributes.GetString("orders", "")).Count == 0) { Tell(player, name + " has no orders yet."); return; }
                    locust.SetRunning(true);
                    Tell(player, name + " sets sail.");
                    break;
                case FleetAdminPacket.Stop:
                    if (locust == null) { Tell(player, name + " is out of sight: go to it first, then drop anchor."); return; }
                    locust.SetRunning(false);
                    Tell(player, name + " drops anchor.");
                    break;
                case FleetAdminPacket.GoTo:
                    double x = locust != null ? locust.Boat.Pos.X : ship.X, y = locust != null ? locust.Boat.Pos.Y : ship.Y, z = locust != null ? locust.Boat.Pos.Z : ship.Z;
                    player.Entity?.TeleportToDouble(x, y + 3, z);
                    Tell(player, "Taken to " + name + ".");
                    break;
            }
            Send();
        }

        // ---------------------------------------------------------------- when the next boats come to a dock

        /// <summary>Whether a stop of that name may be this dock: the dock's own name, or its port for a stop with no /.</summary>
        static bool Serves(string stopName, string dockName)
        {
            if (MarkerRegistry.SameName(stopName, dockName)) return true;
            return (stopName ?? "").IndexOf('/') < 0 && string.Equals(MarkerRegistry.PortOf(dockName), (stopName ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Seconds until a boat on stop number index of these orders, at x z, comes to the dock: the stops before it at
        /// its pace (a little over the straight line, as the sea routes go), with the waits at the docks between. 0 when
        /// it lies at the dock now; null when its orders never call there.
        /// </summary>
        double? SecondsTo(string dockName, string orders, int index, bool waiting, double waitLeft, double x, double z, double speed)
        {
            List<Stop> stops = Orders.Parse(orders);
            if (stops.Count == 0) return null;
            if (speed < 0.5) speed = 2.5 * OffscreenFleet.SpeedFactor;
            int n = stops.Count, i = ((index % n) + n) % n;
            double t = 0, px = x, pz = z;
            if (waiting)
            {
                if (Serves(stops[i].Name, dockName)) return 0;
                t += Math.Max(0, waitLeft);
                i = (i + 1) % n;
            }
            for (int step = 0; step < n; step++)
            {
                Stop s = stops[(i + step) % n];
                Marker m = system.Markers.Find(s.Name, px, pz);
                if (m == null) return null;
                t += Math.Sqrt((m.X + 0.5 - px) * (m.X + 0.5 - px) + (m.Z + 0.5 - pz) * (m.Z + 0.5 - pz)) * 1.1 / speed;
                px = m.X + 0.5; pz = m.Z + 0.5;
                if (!m.Dock) continue;
                if (Serves(s.Name, dockName)) return t;
                t += s.Wait >= 0 ? s.Wait : SailorLocustSystem.Config.DefaultWaitSeconds;
            }
            return null;
        }

        static string Span(double seconds)
        {
            if (seconds < 90) return "about " + Math.Max(10, (int)Math.Round(seconds / 10) * 10) + " s";
            return "about " + (int)Math.Round(seconds / 60) + " min";
        }

        /// <summary>The line a player reads on clicking a dock: when the next boats come, and whether one lies there now.</summary>
        public string Arrivals(string dockName, int x, int z)
        {
            if (string.IsNullOrWhiteSpace(dockName)) return null;
            var coming = new List<KeyValuePair<double, string>>();
            string here = null;
            double hereLeaves = 0;
            foreach (Entity e in sapi.World.LoadedEntities.Values)
            {
                if (!(e is EntitySailorLocust locust) || !e.Alive || locust.Pilot == null || locust.Boat == null || !locust.Pilot.Running) continue;
                string orders = locust.WatchedAttributes.GetString("orders", "");
                Entity boat = locust.Boat;
                bool waiting = locust.Pilot.Waiting;
                double speed = locust.Pilot.CruiseSpeed > 0.5 ? locust.Pilot.CruiseSpeed : 2.5;
                double? t = SecondsTo(dockName, orders, locust.Pilot.StopIndex, waiting, locust.Pilot.WaitLeft, boat.Pos.X, boat.Pos.Z, speed);
                if (t == null) continue;
                string line = LineOf(orders);
                if (t.Value <= 0 && waiting && (Math.Abs(boat.Pos.X - x) < 40 && Math.Abs(boat.Pos.Z - z) < 40)) { here = boat.GetName() + " (" + line + ")"; hereLeaves = locust.Pilot.WaitLeft; continue; }
                coming.Add(new KeyValuePair<double, string>(Math.Max(0, t.Value), boat.GetName() + " (" + line + ")"));
            }
            foreach (VirtualShip ship in system.Fleet.Ships)
            {
                double? t = SecondsTo(dockName, ship.OrdersText, ship.StopIndex, ship.Waiting, ship.WaitLeft, ship.X, ship.Z, ship.Speed * OffscreenFleet.SpeedFactor);
                if (t == null) continue;
                string name = NameOf(ship) + " (" + LineOf(ship.OrdersText) + ")";
                coming.Add(new KeyValuePair<double, string>(Math.Max(0, t.Value), name));
            }
            coming.Sort((a, b) => a.Key.CompareTo(b.Key));
            var sb = new StringBuilder("[" + dockName + "] ");
            if (here != null) sb.Append("At the dock now: " + here + ", leaves in " + Span(Math.Max(0, hereLeaves)) + ". ");
            if (coming.Count == 0 && here == null) sb.Append("No boat calls here now.");
            else if (coming.Count > 0)
            {
                sb.Append("Next boat in " + Span(coming[0].Key) + ": " + coming[0].Value + ".");
                if (coming.Count > 1) sb.Append(" Then in " + Span(coming[1].Key) + ".");
            }
            return sb.ToString();
        }

        // ---------------------------------------------------------------- keeping the boats of a line apart

        /// <summary>When the last boat of a line left a dock (line|dock, server milliseconds).</summary>
        readonly Dictionary<string, long> lastLeave = new Dictionary<string, long>();
        /// <summary>The name each boat goes by, seen while it was on the water (a boat out of sight has only its code).</summary>
        readonly Dictionary<string, string> names = new Dictionary<string, string>();

        /// <summary>Seconds a round of these orders takes at that pace: the legs (a little over the straight line) and the waits at the docks.</summary>
        double RoundSeconds(string orders, double speed)
        {
            List<Stop> stops = Orders.Parse(orders);
            if (stops.Count < 2 || speed < 0.5) return 0;
            Marker first = system.Markers.Find(stops[0].Name, 0, 0);
            if (first == null) return 0;
            double t = 0, px = first.X + 0.5, pz = first.Z + 0.5;
            for (int k = 1; k <= stops.Count; k++)
            {
                Stop s = stops[k % stops.Count];
                Marker m = system.Markers.Find(s.Name, px, pz);
                if (m == null) return 0;
                t += Math.Sqrt((m.X + 0.5 - px) * (m.X + 0.5 - px) + (m.Z + 0.5 - pz) * (m.Z + 0.5 - pz)) * 1.1 / speed;
                px = m.X + 0.5; pz = m.Z + 0.5;
                if (m.Dock) t += s.Wait >= 0 ? s.Wait : SailorLocustSystem.Config.DefaultWaitSeconds;
            }
            return t;
        }

        int BoatsOnLine(string line)
        {
            int n = 0;
            foreach (Entity e in sapi.World.LoadedEntities.Values)
                if (e is EntitySailorLocust l && l.Alive && l.Boat != null && l.Pilot != null && l.Pilot.Running && LineOf(l.WatchedAttributes.GetString("orders", "")) == line) n++;
            foreach (VirtualShip s in system.Fleet.Ships) if (LineOf(s.OrdersText) == line) n++;
            return n;
        }

        /// <summary>
        /// Seconds more a boat about to leave a dock (remaining: the wait it has left) should stay, so that it leaves the
        /// round time / boats of its line after the boat of its line that left that dock before it (at least nine tenths of
        /// that, at most one whole of it more). 0 to leave as it would.
        /// </summary>
        public double ExtraHold(string orders, string stopName, double speed, double remaining)
        {
            if (!SailorLocustSystem.Config.KeepLinesSpaced) return 0;
            string line = LineOf(orders);
            if (line == "no line") return 0;
            if (!lastLeave.TryGetValue(line + "|" + MarkerRegistry.Norm(stopName).ToLowerInvariant(), out long last)) return 0;
            int n = BoatsOnLine(line);
            if (n < 2) return 0;
            double round = RoundSeconds(orders, speed);
            if (round <= 0) return 0;
            double headway = round / n;
            double leaveAt = (sapi.World.ElapsedMilliseconds - last) / 1000.0 + Math.Max(0, remaining);
            double want = 0.9 * headway;
            return leaveAt >= want ? 0 : Math.Min(want - leaveAt, headway);
        }

        /// <summary>A boat of that line left that dock now.</summary>
        public void RecordLeave(string orders, string stopName)
        {
            string line = LineOf(orders);
            if (line == "no line") return;
            lastLeave[line + "|" + MarkerRegistry.Norm(stopName).ToLowerInvariant()] = sapi.World.ElapsedMilliseconds;
        }

        /// <summary>A boat out of sight by the name it had on the water (or its code, until it has been seen).</summary>
        string NameOf(VirtualShip ship)
        {
            if (ship.ShipId != null && names.TryGetValue(ship.ShipId, out string seen)) return seen;
            return ship.BoatCode.Substring(ship.BoatCode.IndexOf(':') + 1);
        }

        static void Tell(IServerPlayer player, string text) { player.SendMessage(GlobalConstants.GeneralChatGroup, "[Sailor Locust] " + SailorLocustSystem.ChatSafe(text), EnumChatType.CommandSuccess); }

        string OwnerName(string uid)
        {
            if (string.IsNullOrEmpty(uid)) return null;
            return sapi.PlayerData.GetPlayerDataByUid(uid)?.LastKnownPlayername ?? uid;
        }

        static string StatusText(string status)
        {
            if (string.IsNullOrEmpty(status)) return "";
            string[] parts = status.Split('|');
            var args = new object[parts.Length - 1];
            for (int i = 1; i < parts.Length; i++) args[i - 1] = parts[i];
            return SailorLocustSystem.T(parts[0], args);
        }

        void Send()
        {
            if (channel == null) return;
            List<IServerPlayer> admins = null;
            foreach (IPlayer p in sapi.World.AllOnlinePlayers) if (p is IServerPlayer sp && IsAdmin(sp)) (admins ?? (admins = new List<IServerPlayer>())).Add(sp);
            if (admins == null) return;
            var packet = new FleetPacket();
            foreach (ShipView v in All())
            {
                packet.Xs.Add(v.X); packet.Zs.Add(v.Z); packet.Titles.Add(v.Title); packet.Details.Add(v.Detail); packet.Unseen.Add(v.Unseen);
                packet.Ids.Add(v.Id ?? ""); packet.OrdersTexts.Add(v.OrdersText ?? ""); packet.Running.Add(v.Running);
                packet.Lines.Add(v.Line ?? "");
            }
            packet.StopNames = StopNamesNow();
            channel.SendPacket(packet, admins.ToArray());
        }
    }

    /// <summary>The boats under orders on the game's world map, for an admin: the server sends them, this draws them.</summary>
    public class FleetMapLayer : MapLayer
    {
        public const string Code = "sailorlocust-fleet";
        const string Icon = "sailorlocust:textures/icons/boat.svg";
        static readonly int OnWater = unchecked((int)0xFFE08A2A), OutOfSight = unchecked((int)0xFF8FA6B8);
        /// <summary>The last list from the server (the client keeps one).</summary>
        public static FleetPacket Latest;

        readonly ICoreClientAPI capi;
        readonly Dictionary<string, LoadedTexture> icons = new Dictionary<string, LoadedTexture>();
        readonly Vec3d world = new Vec3d();
        Vec2f view = new Vec2f();
        bool failed;

        public FleetMapLayer(ICoreAPI api, IWorldMapManager mapSink) : base(api, mapSink)
        {
            capi = api as ICoreClientAPI;
            ZIndex = 3;
        }

        public override string Title { get { return "Sailor Locust: boats"; } }
        public override string LayerGroupCode { get { return Code; } }
        public override EnumMapAppSide DataSide { get { return EnumMapAppSide.Client; } }

        public static void Register(ICoreClientAPI capi)
        {
            try
            {
                WorldMapManager manager = capi.ModLoader.GetModSystem<WorldMapManager>();
                manager?.RegisterMapLayer<FleetMapLayer>(Code, 0.8);
            }
            catch (Exception e) { capi.Logger.Warning("[sailorlocust] the boats could not be put on the world map: " + e.Message); }
        }

        static float Px() { return (float)Math.Ceiling(16 * RuntimeEnv.GUIScale); }

        LoadedTexture Texture(int color, int px)
        {
            string key = color + "|" + px;
            if (icons.TryGetValue(key, out LoadedTexture t)) return t;
            try { t = capi.Gui.LoadSvgWithPadding(new AssetLocation(Icon), px, px, 1, color); }
            catch (Exception e) { capi.Logger.Warning("[sailorlocust] boat icon not read: " + e.Message); t = null; }
            icons[key] = t;
            return t;
        }

        public override void Render(GuiElementMap mapElem, float dt)
        {
            FleetPacket p = Latest;
            if (failed || !Active || capi == null || p == null || p.Xs.Count == 0) return;
            try
            {
                float px = Px();
                double left = mapElem.Bounds.renderX, top = mapElem.Bounds.renderY;
                capi.Render.PushScissor(mapElem.Bounds, true);
                try
                {
                    for (int i = 0; i < p.Xs.Count && i < p.Zs.Count; i++)
                    {
                        bool unseen = i < p.Unseen.Count && p.Unseen[i];
                        LoadedTexture t = Texture(unseen ? OutOfSight : OnWater, (int)px);
                        if (t == null) continue;
                        world.Set(p.Xs[i], 0, p.Zs[i]);
                        mapElem.TranslateWorldPosToViewPos(world, ref view);
                        capi.Render.Render2DTexturePremultipliedAlpha(t.TextureId, (float)(left + view.X - px / 2), (float)(top + view.Y - px / 2), px, px, 60, null);
                    }
                }
                finally { capi.Render.PopScissor(); }
            }
            catch (Exception e)
            {
                failed = true;
                capi.Logger.Error("[sailorlocust] drawing the boats on the world map failed, the layer stops: " + e);
            }
        }

        public override void OnMouseMoveClient(MouseEvent args, GuiElementMap mapElem, StringBuilder hoverText)
        {
            FleetPacket p = Latest;
            if (failed || !Active || p == null) return;
            float half = Px() / 2 + 2;
            double mx = args.X - mapElem.Bounds.renderX, my = args.Y - mapElem.Bounds.renderY;
            for (int i = 0; i < p.Xs.Count && i < p.Zs.Count; i++)
            {
                world.Set(p.Xs[i], 0, p.Zs[i]);
                mapElem.TranslateWorldPosToViewPos(world, ref view);
                if (Math.Abs(view.X - mx) > half || Math.Abs(view.Y - my) > half) continue;
                if (i < p.Titles.Count) hoverText.AppendLine(p.Titles[i]);
                if (i < p.Details.Count) hoverText.AppendLine(p.Details[i]);
            }
        }

        public override void Dispose()
        {
            foreach (LoadedTexture t in icons.Values) t?.Dispose();
            icons.Clear();
            base.Dispose();
        }
    }
}
