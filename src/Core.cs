// Sailor Locust: a locust that takes the helm of a boat and sails it between named docks.
// Inspired by the Conductor Locust of Yang's Transport Tycoon and by Boat Autopilot (Majke): the idea only, no code and
// no assets of either.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace SailorLocust
{
    public class SailorConfig
    {
        /// <summary>False removes the mod's grid recipes: the items then come only from creative or from staff.</summary>
        public bool EnableRecipes = true;
        /// <summary>World generation's ocean map value from which a 32 block cell counts as open sea for the long route.</summary>
        public int OceanThreshold = 40;
        /// <summary>Blocks from a dock at which the boat counts as arrived.</summary>
        public double ArrivalRadius = 7;
        /// <summary>
        /// Blocks from a buoy of the route at which it counts as passed: a buoy is a mark to sail by, not a place to
        /// call at. (The buoys of a port, its way in and its way out, are passed at 9 blocks at most.)
        /// </summary>
        public double BuoyPassRadius = 24;
        /// <summary>Blocks from a port at which a boat asks for a berth (docks of the same name are the berths of one port).</summary>
        public double BerthAskDistance = 96;
        /// <summary>Seconds waited at a dock when the orders give none.</summary>
        public int DefaultWaitSeconds = 60;
        /// <summary>Sail setting on open water for boats with sails (0 furled, 1 half, 2 full).</summary>
        public int CruiseSail = 2;
        /// <summary>
        /// On open water (more than 96 blocks from the berth it makes for, no other boat within 48, its next mark more than 60 off,
        /// clear water round it and the bow on the way) the locust drives the boat this many times harder than elsewhere.
        /// 2 gives what a player at the helm gets from the same sail or oars; 1 keeps the slower pace everywhere. Ports,
        /// docks, buoys and the work of coming in always go at the slower pace. At most 3, and never faster than the boat can
        /// still come round within 24 blocks: a hull that turns slowly for its speed (Shipwright's) keeps the pace it had.
        /// </summary>
        public double OpenSeaBoost = 2;
        /// <summary>
        /// True: only whoever placed a sailor locust (or a server admin) may change its orders, stop it or take it back;
        /// anyone may come aboard and ride. False: any player may give it orders.
        /// </summary>
        public bool OwnerOnly = true;
        /// <summary>Etapa 2: sail on by time along the route while nobody is near (the boat leaves the world and comes back).</summary>
        public bool OffscreenSailing = true;
        /// <summary>Logs the pilot's decisions.</summary>
        public bool Debug = false;
        /// <summary>A boat under orders with no player within UnseenDistance blocks leaves the world and sails on by time; it is put back when one comes within UnseenDistance - 40.</summary>
        public bool HideUnseen = true;
        public int UnseenDistance = 160;
        /// <summary>The ship's bell, rung at a dock this many seconds before the boat leaves (the call to board); 0: no bell.</summary>
        public double BellSecondsBefore = 10;
        /// <summary>The sound of the bell (any sound asset the server and the players have); empty: no bell.</summary>
        public string BellSound = "game:sounds/effect/deepbell";
        /// <summary>Blocks around the boat at which the bell is heard.</summary>
        public float BellRange = 48;
        /// <summary>Strokes of the same bell when a boat ties up at a dock (0: none): two, so it is told by ear from the one stroke before it leaves.</summary>
        public int ArrivalBellStrokes = 2;
        /// <summary>True: a boat about to leave a dock stays on, when need be, until the boat of its line that left that dock before it is a round time / boats of the line ahead (nine tenths of it at least), so the boats of a line spread out by themselves.</summary>
        public bool KeepLinesSpaced = true;
        /// <summary>The version of this file: one written by an older version of the mod is brought up to the defaults that changed since.</summary>
        public int ConfigVersion = 0;

        /// <summary>
        /// A file from before 0.5.1 held the old defaults, written out: a buoy passed at 9 blocks, locusts open to any
        /// player. Those two are moved to the new defaults; a value somebody chose (any other) is kept.
        /// </summary>
        public bool BringUpToDate()
        {
            if (ConfigVersion >= 2) return false;
            bool changed = false;
            if (BuoyPassRadius == 9) { BuoyPassRadius = new SailorConfig().BuoyPassRadius; changed = true; }
            if (!OwnerOnly) { OwnerOnly = true; changed = true; }
            ConfigVersion = 2;
            return changed;
        }
    }

    public class Marker
    {
        public string Name;
        public int X, Y, Z;
        public bool Dock;
        /// <summary>A dock post looks one of eight ways, towards its water (Docking); -1: not said yet.</summary>
        public int Facing = -1;
        /// <summary>A dock the player keeps for small boats: a boat longer than Pilot.SmallLength is never given it.</summary>
        public bool SmallOnly;
        /// <summary>For a buoy: 0 a buoy of the route; 1 the waiting area of the port of its name; 2 the way out of that port; 3 the way in (every boat bound for the port passes it).</summary>
        public int Role;
        public const int RoleRoute = 0, RoleWait = 1, RoleExit = 2, RoleEntry = 3;
    }

    /// <summary>The docks and buoys of the world by name, kept in the savegame so a route can be worked out to a dock whose chunk is not loaded.</summary>
    public class MarkerRegistry
    {
        const string SaveKey = "sailorlocust-markers";
        readonly ICoreServerAPI sapi;
        readonly Dictionary<long, Marker> byPos = new Dictionary<long, Marker>();

        public MarkerRegistry(ICoreServerAPI sapi) { this.sapi = sapi; }

        static long Key(int x, int y, int z) { return ((long)x & 0x3FFFFF) | (((long)z & 0x3FFFFF) << 22) | (((long)y & 0xFFFF) << 44); }

        public int Count { get { return byPos.Count; } }
        public IEnumerable<Marker> All { get { return byPos.Values; } }

        public void Set(BlockPos pos, string name, bool dock, int facing = -1, bool smallOnly = false, int role = 0)
        {
            byPos[Key(pos.X, pos.Y, pos.Z)] = new Marker { Name = name, X = pos.X, Y = pos.Y, Z = pos.Z, Dock = dock, Facing = facing, SmallOnly = smallOnly, Role = dock ? 0 : role };
        }

        public void Remove(BlockPos pos) { byPos.Remove(Key(pos.X, pos.Y, pos.Z)); }

        // ---------------------------------------------------------------- names: a port and its berths
        // A dock named "Capital / West" is the berth West of the port Capital. A stop "Capital / West" is that dock only;
        // a stop "Capital" is any free berth of the port (docks named "Capital" and every "Capital / ..."). The buoys of a
        // port (way in, way out, waiting area) are named after the port and serve all its berths.

        /// <summary>A name with the blanks around the / made one: "Capital/West" and "Capital /  West" are "Capital / West".</summary>
        public static string Norm(string name)
        {
            if (name == null) return "";
            int cut = name.IndexOf('/');
            return cut < 0 ? name.Trim() : name.Substring(0, cut).Trim() + " / " + name.Substring(cut + 1).Trim();
        }

        /// <summary>The port a name belongs to: the part before the /, or the whole name.</summary>
        public static string PortOf(string name)
        {
            if (name == null) return "";
            int cut = name.IndexOf('/');
            return (cut < 0 ? name : name.Substring(0, cut)).Trim();
        }

        public static bool SameName(string a, string b) { return string.Equals(Norm(a), Norm(b), StringComparison.OrdinalIgnoreCase); }

        public static bool SamePort(string a, string b) { return string.Equals(PortOf(a), PortOf(b), StringComparison.OrdinalIgnoreCase); }

        /// <summary>Whether this dock is a stop of that name: by its own name, or, for a stop with no /, as a berth of that port.</summary>
        static bool DockAnswers(Marker m, string wanted)
        {
            if (SameName(m.Name, wanted)) return true;
            return wanted.IndexOf('/') < 0 && string.Equals(PortOf(m.Name), wanted.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The marker of that name (case and outer blanks ignored); of several, the nearest to the given point.</summary>
        public Marker Find(string name, double nearX, double nearZ)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            string wanted = name.Trim();
            Marker best = null; double bestDist = double.MaxValue;
            // a name that has docks is a port: its stop is a dock, never a buoy that happens to share the name
            bool port = false;
            foreach (Marker m in byPos.Values) if (m.Dock && DockAnswers(m, wanted)) { port = true; break; }
            foreach (Marker m in byPos.Values)
            {
                if (m.Role != Marker.RoleRoute || (port && !m.Dock)) continue;
                if (m.Dock ? !DockAnswers(m, wanted) : !SameName(m.Name, wanted)) continue;
                double dx = m.X - nearX, dz = m.Z - nearZ, d = dx * dx + dz * dz;
                if (d < bestDist) { bestDist = d; best = m; }
            }
            return best;
        }

        /// <summary>
        /// The buoy of that port with that role (waiting area, way out) nearest to the point, or null. A buoy named after
        /// the berth itself ("Capital / West") serves that berth; one named after the port serves all its berths.
        /// </summary>
        public Marker FindRole(string port, int role, double nearX, double nearZ)
        {
            if (string.IsNullOrWhiteSpace(port)) return null;
            string wanted = port.Trim(), ofPort = PortOf(wanted);
            Marker best = null; double bestDist = double.MaxValue;
            foreach (Marker m in byPos.Values)
            {
                if (m.Dock || m.Role != role || !(SameName(m.Name, wanted) || SameName(m.Name, ofPort))) continue;
                double d = Sq(m.X - nearX) + Sq(m.Z - nearZ);
                if (d < bestDist) { bestDist = d; best = m; }
            }
            return best;
        }

        /// <summary>Every marker of that name: docks of one name are the berths of one port, and a port's name takes in its "Port / berth" docks.</summary>
        public List<Marker> FindAll(string name)
        {
            var list = new List<Marker>();
            if (string.IsNullOrWhiteSpace(name)) return list;
            string wanted = name.Trim();
            foreach (Marker m in byPos.Values) if (m.Dock ? DockAnswers(m, wanted) : SameName(m.Name, wanted)) list.Add(m);
            return list;
        }

        public List<Marker> Nearest(double x, double z, int max)
        {
            var list = new List<Marker>(byPos.Values);
            list.Sort((a, b) => (Sq(a.X - x) + Sq(a.Z - z)).CompareTo(Sq(b.X - x) + Sq(b.Z - z)));
            if (list.Count > max) list.RemoveRange(max, list.Count - max);
            return list;
        }

        static double Sq(double v) { return v * v; }

        public void Load()
        {
            byPos.Clear();
            byte[] data = sapi.WorldManager.SaveGame.GetData(SaveKey);
            if (data == null || data.Length < 4) return;
            try
            {
                using (var reader = new BinaryReader(new MemoryStream(data)))
                {
                    int version = reader.ReadInt32();
                    int count = reader.ReadInt32();
                    for (int i = 0; i < count; i++)
                    {
                        var m = new Marker { Name = reader.ReadString(), X = reader.ReadInt32(), Y = reader.ReadInt32(), Z = reader.ReadInt32(), Dock = reader.ReadBoolean() };
                        if (version >= 2) m.Facing = reader.ReadInt32();
                        if (version >= 3) { m.SmallOnly = reader.ReadBoolean(); m.Role = reader.ReadInt32(); }
                        byPos[Key(m.X, m.Y, m.Z)] = m;
                    }
                }
            }
            catch (Exception e) { sapi.Logger.Warning("[sailorlocust] could not read the saved docks and buoys: " + e.Message); }
        }

        public void Save()
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(3);
                writer.Write(byPos.Count);
                foreach (Marker m in byPos.Values) { writer.Write(m.Name ?? ""); writer.Write(m.X); writer.Write(m.Y); writer.Write(m.Z); writer.Write(m.Dock); writer.Write(m.Facing); writer.Write(m.SmallOnly); writer.Write(m.Role); }
                writer.Flush();
                sapi.WorldManager.SaveGame.StoreData(SaveKey, stream.ToArray());
            }
        }
    }

    public class SailorLocustSystem : ModSystem
    {
        public const string Domain = "sailorlocust";
        public static SailorConfig Config = new SailorConfig();

        public ICoreServerAPI sapi;
        public MarkerRegistry Markers;
        public OceanGrid Ocean;
        public OffscreenFleet Fleet;
        public Berths Berths;
        public RouteShare Routes;
        public FleetWatch Watch;
        LocalNav sharedNav;
        /// <summary>One look at the blocks at a time is enough: the server's game thread runs the pilots one after another.</summary>
        public LocalNav SharedNav { get { return sharedNav ?? (sharedNav = new LocalNav(sapi)); } }

        public override void Start(ICoreAPI api)
        {
            api.RegisterEntity("EntitySailorLocust", typeof(EntitySailorLocust));
            api.RegisterItemClass("ItemSailorLocust", typeof(ItemSailorLocust));
            api.RegisterItemClass("ItemSailorWand", typeof(ItemSailorWand));
            api.RegisterBlockClass("BlockSailorMarker", typeof(BlockSailorMarker));
            api.RegisterBlockEntityClass("SailorMarker", typeof(BlockEntitySailorMarker));
        }

        public const string HotkeyOrders = "sailorlocust-orders";

        public override void StartClientSide(ICoreClientAPI api)
        {
            // out at sea the locust's seat is out of reach from another seat, and from the water: a key opens its orders
            new BerthPreview(api);
            RouteShare.StartClient(api);
            FleetMapLayer.Register(api);
            StopsMapLayer.Register(api);
            api.Input.RegisterHotKey(HotkeyOrders, "Sailor Locust: sailing orders", GlKeys.O, HotkeyType.GUIOrOtherControls);
            api.Input.SetHotKeyHandler(HotkeyOrders, combo =>
            {
                if (GuiDialogSailingOrders.Current != null) { GuiDialogSailingOrders.Current.TryClose(); return true; }
                EntityPlayer me = api.World.Player?.Entity;
                if (me == null) return true;
                EntitySailorLocust pick = null;
                Entity boat = me.MountedOn?.MountSupplier?.OnEntity;
                if (boat != null) pick = api.World.GetEntityById(boat.WatchedAttributes.GetLong(EntitySailorLocust.LocustAttr)) as EntitySailorLocust;
                if (pick == null)
                {
                    double best = 14 * 14;
                    foreach (Entity e in api.World.LoadedEntities.Values)
                    {
                        if (!(e is EntitySailorLocust locust) || !e.Alive) continue;
                        double d = e.Pos.SquareDistanceTo(me.Pos.XYZ);
                        if (d < best) { best = d; pick = locust; }
                    }
                }
                if (pick == null) { api.TriggerIngameError(this, "nolocust", T("err-nolocust")); return true; }
                if (!pick.MineToCommand(api.World.Player)) { api.TriggerIngameError(this, "err-notowner", T("helm-owner", pick.OwnerName)); return true; }
                api.Network.SendEntityPacket(pick.EntityId, EntitySailorLocust.PacketRefresh, null);
                new GuiDialogSailingOrders(api, pick).TryOpen();
                return true;
            });
            // the fleet sheet, for admins: Shift+O, or .sailorfleet in the chat
            api.Input.RegisterHotKey(HotkeyFleet, "Sailor Locust: the fleet (server admins)", GlKeys.O, HotkeyType.GUIOrOtherControls, false, false, true);
            api.Input.SetHotKeyHandler(HotkeyFleet, combo => { ToggleFleet(api); return true; });
            api.ChatCommands.Create("sailorfleet")
                .WithDescription("Sailor Locust: the fleet sheet, every boat and its orders (server admins)")
                .HandleWith(args => { ToggleFleet(api); return TextCommandResult.Success(); });
        }

        public const string HotkeyFleet = "sailorlocust-fleet";

        static void ToggleFleet(ICoreClientAPI api)
        {
            if (GuiDialogFleet.Current != null) { GuiDialogFleet.Current.TryClose(); return; }
            if (FleetMapLayer.Latest == null) api.ShowChatMessage("[Sailor Locust] The fleet comes from the server to its admins every few seconds; if the sheet stays empty, you are not one.");
            new GuiDialogFleet(api).TryOpen();
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            try
            {
                SailorConfig loaded = api.LoadModConfig<SailorConfig>("sailorlocust.json");
                if (loaded != null) Config = loaded;
                if (Config.BringUpToDate() && loaded != null) api.Logger.Notification("[sailorlocust] settings from an older version: buoys are now passed at " + Config.BuoyPassRadius + " blocks and only its owner gives a locust orders (BuoyPassRadius, OwnerOnly in ModConfig/sailorlocust.json)");
                api.StoreModConfig(Config, "sailorlocust.json");
            }
            catch (Exception e) { api.Logger.Warning("[sailorlocust] config not read, defaults used: " + e.Message); }

            Markers = new MarkerRegistry(api);
            Ocean = new OceanGrid(api);
            Fleet = new OffscreenFleet(this);
            Berths = new Berths(api);
            Routes = new RouteShare(this);
            api.Event.SaveGameLoaded += () => { Markers.Load(); Fleet.Load(); Routes.Load(); };
            api.Event.GameWorldSave += () => { Markers.Save(); Fleet.Save(); Routes.Save(); };
            api.Event.ServerRunPhase(EnumServerRunPhase.WorldReady, () =>
            {
                if (!Config.EnableRecipes)
                {
                    int removed = api.World.GridRecipes.RemoveAll(r => r?.Name != null && r.Name.Domain == Domain);
                    api.Logger.Notification("[sailorlocust] recipes off by config: " + removed + " removed");
                }
                Ocean.Init();
            });
            Fleet.Start();
            Routes.Start();
            Watch = new FleetWatch(this);
            Watch.Start(Routes.Net);
            api.Event.OnPlayerInteractEntity += OnInteractBoat;
            SailorCommands.Register(this);
            SelfTest.MaybeStart(this);
        }

        /// <summary>
        /// The locust sits inside the boat, behind the box of its seat: a click meant for it lands on that box. So a
        /// right click on the seat the locust sits in opens its sailing orders, and with sneak takes the locust back.
        /// </summary>
        void OnInteractBoat(Entity entity, IPlayer byPlayer, ItemSlot slot, Vec3d hitPosition, int mode, ref EnumHandling handling)
        {
            if (mode != (int)EnumInteractMode.Interact || entity == null || entity is EntityAgent) return;
            long locustId = entity.WatchedAttributes.GetLong(EntitySailorLocust.LocustAttr);
            if (locustId == 0) return;
            var locust = sapi.World.GetEntityById(locustId) as EntitySailorLocust;
            var player = byPlayer as IServerPlayer;
            if (locust == null || !locust.Alive || player?.Entity == null) return;
            IMountableSeat seat = locust.PerchSeat(entity);
            if (seat?.Config == null) return;
            var boxes = entity.GetBehavior<EntityBehaviorSelectionBoxes>();
            int index = player.Entity.EntitySelection?.SelectionBoxIndex ?? 0;
            if (boxes?.selectionBoxes == null || index <= 0 || index - 1 >= boxes.selectionBoxes.Length) return;
            if (boxes.selectionBoxes[index - 1]?.AttachPoint?.Code != seat.Config.APName) return;
            handling = EnumHandling.PreventDefault;
            if (!locust.MayCommand(player)) return;
            if (player.Entity.Controls.Sneak) { locust.DropAsItem(player); return; }
            locust.UpdateKnown();
            sapi.Network.SendEntityPacket(player, locust.EntityId, EntitySailorLocust.PacketOpen, null);
        }

        public static string T(string key, params object[] args) { return Lang.Get(Domain + ":" + key, args); }

        /// <summary>
        /// Text for the chat, which reads it as VTML, and the game joins a tab's whole history into one VTML text: a bare
        /// &lt; or &gt; (a line "Capital &gt; South Dock", a name a player typed) opens a tag that never closes, and every
        /// later line of that tab goes unseen until the player clears the chat. Written as &amp;lt; and &amp;gt;, they show as they are.
        /// </summary>
        public static string ChatSafe(string text) { return text?.Replace("<", "&lt;").Replace(">", "&gt;"); }

        /// <summary>Puts a new sailor locust at the helm of that boat. Returns the reason it could not, as a lang key, or null.</summary>
        public string Install(Entity boat, string ownerUid, out EntitySailorLocust locust, string shipId = null)
        {
            locust = null;
            if (boat == null || boat is EntityAgent) return "err-notvessel";
            EntityBehaviorSeatable seatable = boat.GetBehavior<EntityBehaviorSeatable>();
            if (seatable == null || seatable.Seats == null) return "err-notvessel";
            if (BoatDrive.For(boat) == null) return "err-notvessel";
            if (sapi.World.GetEntityById(boat.WatchedAttributes.GetLong(EntitySailorLocust.LocustAttr)) is EntitySailorLocust there && there.Alive) return "err-hasone";
            IMountableSeat free = null;
            foreach (IMountableSeat seat in seatable.Seats)
            {
                if (seat.Config == null || !seat.Config.Controllable) continue;
                if (free == null || (free.Passenger != null && seat.Passenger == null)) free = seat;
            }
            if (free == null) return "err-notvessel";

            EntityProperties type = sapi.World.GetEntityType(new AssetLocation(Domain, "sailorlocust"));
            if (type == null) return "err-notvessel";
            var e = (EntitySailorLocust)sapi.World.ClassRegistry.CreateEntity(type);
            e.Pos.SetPos(boat.Pos.X, boat.Pos.Y + 0.5, boat.Pos.Z);
            e.Pos.Yaw = boat.Pos.Yaw;
            e.WatchedAttributes.SetString("ownerUid", ownerUid ?? "");
            // for the player's game: whose it is, and whether that matters on this server
            if (!string.IsNullOrEmpty(ownerUid)) e.WatchedAttributes.SetString("ownerName", sapi.PlayerData.GetPlayerDataByUid(ownerUid)?.LastKnownPlayername ?? "");
            e.WatchedAttributes.SetBool("ownerOnly", Config.OwnerOnly);
            sapi.World.SpawnEntity(e);
            e.Attach(boat, free);
            Fleet.Enlist(boat, e, shipId);
            locust = e;
            return null;
        }
    }

    public class ItemSailorLocust : Item
    {
        public override void OnHeldInteractStart(ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, bool firstEvent, ref EnumHandHandling handling)
        {
            Entity target = entitySel?.Entity;
            if (target == null || target is EntityAgent || target.GetBehavior<EntityBehaviorSeatable>() == null)
            {
                base.OnHeldInteractStart(slot, byEntity, blockSel, entitySel, firstEvent, ref handling);
                return;
            }
            // handled here on both sides, so the player is not seated in the boat instead
            handling = EnumHandHandling.PreventDefault;
            if (api.Side != EnumAppSide.Server || !firstEvent) return;
            var player = (byEntity as EntityPlayer)?.Player as IServerPlayer;
            var system = api.ModLoader.GetModSystem<SailorLocustSystem>();
            string error = system.Install(target, player?.PlayerUID, out _);
            if (error != null)
            {
                player?.SendIngameError(error, SailorLocustSystem.T(error));
                return;
            }
            if (player == null || player.WorldData.CurrentGameMode != EnumGameMode.Creative)
            {
                slot.TakeOut(1);
                slot.MarkDirty();
            }
            player?.SendMessage(GlobalConstants.InfoLogChatGroup, SailorLocustSystem.T("msg-installed"), EnumChatType.Notification);
        }
    }

    public class BlockSailorMarker : Block
    {
        public override bool DoPlaceBlock(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, ItemStack byItemStack)
        {
            if (!base.DoPlaceBlock(world, byPlayer, blockSel, byItemStack)) return false;
            // a dock post looks the way of whoever places it: that is where its berth is
            if (world.Side == EnumAppSide.Server && byPlayer?.Entity != null)
            {
                var be = world.BlockAccessor.GetBlockEntity(blockSel.Position) as BlockEntitySailorMarker;
                if (be != null)
                {
                    // whoever places it owns it: only they (or the server staff) may rename it, give it a role or turn it
                    be.OwnerUid = byPlayer.PlayerUID ?? "";
                    if (be.IsDock) be.SetFacing(Docking.FacingOf(byPlayer.Entity));
                    be.MarkDirty(true);
                }
            }
            return true;
        }

        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            // with sneak: the sheet to name it (the server decides who may); without: a dock tells when its next boats come
            bool sneak = byPlayer?.Entity?.Controls?.Sneak == true;
            var be = world.BlockAccessor.GetBlockEntity(blockSel.Position) as BlockEntitySailorMarker;
            if (world.Side == EnumAppSide.Client)
            {
                if (sneak) be?.OpenDialog();
            }
            else if (!sneak && be != null && be.IsDock && byPlayer is IServerPlayer sp)
            {
                SailorLocustSystem system = world.Api.ModLoader.GetModSystem<SailorLocustSystem>();
                string text = system?.Watch?.Arrivals(be.MarkerName, blockSel.Position.X, blockSel.Position.Z);
                if (text != null) sp.SendMessage(GlobalConstants.GeneralChatGroup, SailorLocustSystem.ChatSafe(text), EnumChatType.Notification);
            }
            return true;
        }
    }

    public class BlockEntitySailorMarker : BlockEntity
    {
        public const int PacketRename = 1001, PacketTurn = 1002, PacketSmall = 1003, PacketRole = 1004;
        /// <summary>For a buoy: Marker.Role.</summary>
        public int Role;
        public string MarkerName = "";
        /// <summary>Who placed it (empty for a dock or buoy placed before 0.5.7: the server staff only may change those).</summary>
        public string OwnerUid = "";
        /// <summary>Kept for small boats only (Marker.SmallOnly).</summary>
        public bool SmallOnly;
        /// <summary>The way the dock looks, 0 to 7 (Docking); -1 until said.</summary>
        public int Facing = -1;

        public void SetFacing(int facing)
        {
            Facing = facing;
            Registry?.Set(Pos, MarkerName, IsDock, Facing, SmallOnly, Role);
            MarkDirty(true);
        }

        /// <summary>Told by the server: a dock has this buoy's name (shown so the player knows the buoy is not a stop).</summary>
        public bool SharesPortName;

        public bool IsDock { get { return Block?.Attributes == null || Block.Attributes["markerKind"].AsString("dock") == "dock"; } }

        MarkerRegistry Registry { get { return (Api as ICoreServerAPI)?.ModLoader.GetModSystem<SailorLocustSystem>()?.Markers; } }

        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);
            // the savegame's list is the reference; a loaded block puts itself back if the list lost it
            if (api.Side == EnumAppSide.Server && !string.IsNullOrEmpty(MarkerName))
            {
                // a way to look found for it while its chunk was away is kept
                Marker known = Registry?.Find(MarkerName, Pos.X, Pos.Z);
                if (Facing < 0 && known != null && known.X == Pos.X && known.Y == Pos.Y && known.Z == Pos.Z) Facing = known.Facing;
                Registry?.Set(Pos, MarkerName, IsDock, Facing, SmallOnly, Role);
            }
        }

        public override void OnBlockPlaced(ItemStack byItemStack = null)
        {
            base.OnBlockPlaced(byItemStack);
            if (Api.Side != EnumAppSide.Server) return;
            if (string.IsNullOrEmpty(MarkerName))
            {
                // a name of its own from the start, so two unnamed docks are never the same stop
                string tag = (Math.Abs(Pos.X * 31 + Pos.Z * 17 + Pos.Y) % 9000 + 1000).ToString();
                MarkerName = IsDock ? "Dock " + tag : "Buoy " + tag;
            }
            Registry?.Set(Pos, MarkerName, IsDock, Facing, SmallOnly, Role);
            MarkDirty(true);
        }

        public override void OnBlockRemoved()
        {
            base.OnBlockRemoved();
            if (Api?.Side == EnumAppSide.Server) Registry?.Remove(Pos);
        }

        public override void ToTreeAttributes(ITreeAttribute tree)
        {
            base.ToTreeAttributes(tree);
            tree.SetString("markerName", MarkerName ?? "");
            tree.SetInt("facing", Facing);
            tree.SetBool("smallOnly", SmallOnly);
            tree.SetInt("role", Role);
            tree.SetString("ownerUid", OwnerUid ?? "");
            if (Api is ICoreServerAPI sapi2 && !IsDock) { Marker port = Registry?.Find(MarkerName, Pos.X, Pos.Z); tree.SetBool("sharesPort", port != null && port.Dock); }
        }

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldAccessForResolve)
        {
            base.FromTreeAttributes(tree, worldAccessForResolve);
            MarkerName = tree.GetString("markerName", "");
            Facing = tree.GetInt("facing", -1);
            SmallOnly = tree.GetBool("smallOnly", false);
            Role = tree.GetInt("role", 0);
            OwnerUid = tree.GetString("ownerUid", "");
            SharesPortName = tree.GetBool("sharesPort", false);
        }

        public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
        {
            base.GetBlockInfo(forPlayer, dsc);
            dsc.AppendLine(SailorLocustSystem.T(IsDock ? "marker-info-dock" : "marker-info-buoy", MarkerName));
            if (IsDock && SmallOnly) dsc.AppendLine(SailorLocustSystem.T("marker-info-small", (int)Pilot.SmallLength));
            if (!IsDock && Role == Marker.RoleWait) dsc.AppendLine(SailorLocustSystem.T("marker-info-wait", MarkerName));
            if (!IsDock && Role == Marker.RoleExit) dsc.AppendLine(SailorLocustSystem.T("marker-info-exit", MarkerName));
            if (!IsDock && Role == Marker.RoleEntry) dsc.AppendLine(SailorLocustSystem.T("marker-info-entry", MarkerName));
            if (!IsDock && Role == Marker.RoleRoute && Api is ICoreClientAPI && !string.IsNullOrEmpty(MarkerName) && SharesPortName) dsc.AppendLine(SailorLocustSystem.T("marker-info-portname"));
        }

        public static string CleanName(string raw)
        {
            if (raw == null) return "";
            var sb = new StringBuilder();
            foreach (char c in raw)
            {
                if (c == ';' || c == '|' || c == '\n' || c == '\r' || c == '\t') continue;
                sb.Append(c);
                if (sb.Length >= 40) break;
            }
            return sb.ToString().Trim();
        }

        /// <summary>
        /// Who may name a dock or buoy, give a buoy its role, turn a berth: the server staff, or whoever placed it (a
        /// renamed dock stops every line that calls at it). One placed before 0.5.7 has no owner: the staff only.
        /// </summary>
        bool MayEdit(IPlayer player)
        {
            if (player == null) return false;
            bool staff = player.Privileges != null && Array.IndexOf(player.Privileges, Privilege.controlserver) >= 0;
            if (staff || (!string.IsNullOrEmpty(OwnerUid) && OwnerUid == player.PlayerUID)) return true;
            (player as IServerPlayer)?.SendMessage(GlobalConstants.GeneralChatGroup, "[Sailor Locust] Only whoever placed this " + (IsDock ? "dock" : "buoy") + " or the server staff may change it.", EnumChatType.CommandError);
            return false;
        }

        public override void OnReceivedClientPacket(IPlayer fromPlayer, int packetid, byte[] data)
        {
            base.OnReceivedClientPacket(fromPlayer, packetid, data);
            if (packetid == PacketRole)
            {
                if (IsDock || !MayEdit(fromPlayer)) return;
                Role = (Role + 1) % 4;
                Registry?.Set(Pos, MarkerName, IsDock, Facing, SmallOnly, Role);
                // the look follows the role: a plain buoy, or a tall beacon, blue for the waiting area, green for the way out
                string code = Role == Marker.RoleWait ? "sailorbeacon-wait" : Role == Marker.RoleExit ? "sailorbeacon-exit" : Role == Marker.RoleEntry ? "sailorbeacon-entry" : "sailorbuoy";
                Block look = Api.World.GetBlock(new AssetLocation(SailorLocustSystem.Domain, code));
                if (look != null && look.Id != 0 && look.Id != Block.Id) Api.World.BlockAccessor.ExchangeBlock(look.Id, Pos);
                MarkDirty(true);
                return;
            }
            if (packetid == PacketSmall)
            {
                if (!IsDock || !MayEdit(fromPlayer)) return;
                SmallOnly = !SmallOnly;
                Registry?.Set(Pos, MarkerName, IsDock, Facing, SmallOnly, Role);
                MarkDirty(true);
                return;
            }
            if (packetid == PacketTurn)
            {
                if (!IsDock || !MayEdit(fromPlayer)) return;
                SetFacing((Math.Max(Facing, -1) + 1) % 8);
                return;
            }
            if (packetid != PacketRename || data == null) return;
            if (!MayEdit(fromPlayer)) return;
            string name = CleanName(Encoding.UTF8.GetString(data));
            if (name.Length == 0) return;
            MarkerName = name;
            Registry?.Set(Pos, MarkerName, IsDock, Facing, SmallOnly, Role);
            MarkDirty(true);
        }

        public void OpenDialog()
        {
            if (Api is ICoreClientAPI capi) new GuiDialogMarkerName(capi, Pos, MarkerName, IsDock, SmallOnly, Role).TryOpen();
        }
    }

    public static class SailorCommands
    {
        // what a command answers a player goes to the chat, where names and lines are made safe (SailorLocustSystem.ChatSafe);
        // the server console shows it as it is
        static string ForCaller(TextCommandCallingArgs args, string text) { return args?.Caller?.Player != null ? SailorLocustSystem.ChatSafe(text) : text; }
        static TextCommandResult Ok(TextCommandCallingArgs args, string text) { return TextCommandResult.Success(ForCaller(args, text)); }
        static TextCommandResult Fail(TextCommandCallingArgs args, string text) { return TextCommandResult.Error(ForCaller(args, text)); }

        public static void Register(SailorLocustSystem system)
        {
            ICoreServerAPI api = system.sapi;
            api.ChatCommands.Create("sailor")
                .WithDescription("Sailor Locust: docks, buoys and boats under way")
                .RequiresPrivilege(Privilege.controlserver)
                .BeginSubCommand("list")
                    .WithDescription("Lists the docks and buoys of the world, numbered for tp and remove")
                    .HandleWith(args =>
                    {
                        List<Marker> listed = Listed(system);
                        var sb = new StringBuilder();
                        sb.AppendLine(listed.Count + " docks and buoys:");
                        for (int i = 0; i < listed.Count; i++) sb.AppendLine((i + 1) + ". " + Describe(listed[i]));
                        return Ok(args, sb.ToString());
                    })
                .EndSubCommand()
                .BeginSubCommand("tp")
                    .WithDescription("Takes you to a dock or buoy: its number in /sailor list, or its name (the nearest of that name)")
                    .WithArgs(api.ChatCommands.Parsers.All("dock or buoy"))
                    .HandleWith(args =>
                    {
                        Entity me = args.Caller.Player?.Entity;
                        if (me == null) return Fail(args, "Only a player in the world can be taken there.");
                        Marker m = Pick(system, args[0] as string, me.Pos.X, me.Pos.Z);
                        if (m == null) return Fail(args, "Unknown dock or buoy: see /sailor list.");
                        me.TeleportToDouble(m.X + 0.5, m.Y + 2, m.Z + 0.5);
                        return Ok(args, "Taken to " + Describe(m));
                    })
                .EndSubCommand()
                .BeginSubCommand("remove")
                    .WithDescription("Takes one dock or buoy out of the world: its number in /sailor list, or its name (the nearest of that name)")
                    .WithArgs(api.ChatCommands.Parsers.All("dock or buoy"))
                    .HandleWith(args =>
                    {
                        Entity me = args.Caller.Entity;
                        Marker m = Pick(system, args[0] as string, me?.Pos.X ?? 0, me?.Pos.Z ?? 0);
                        if (m == null) return Fail(args, "Unknown dock or buoy: see /sailor list.");
                        RemoveMarker(system, m);
                        return Ok(args, "Removing " + Describe(m) + ". /sailor list shows what is left.");
                    })
                .EndSubCommand()
                .BeginSubCommand("orders")
                    .WithDescription("Gives sailing orders to the locust of the boat you sit in, look at or stand by: stops split by |, a wait after ; (/sailor orders Capital; 60 | South Junction | Goodharbour Port; 60 | South Junction)")
                    .WithArgs(api.ChatCommands.Parsers.All("stops"))
                    .HandleWith(args =>
                    {
                        EntitySailorLocust locust = PickLocust(api, args.Caller.Player);
                        if (locust == null) return Fail(args, NoLocust);
                        string text = OrdersText(args[0] as string);
                        string problem = CheckOrders(system, text);
                        if (problem != null) return Fail(args, problem);
                        FleetWatch.ApplyOrders(locust, text);
                        return Ok(args, "Orders given to the locust of " + BoatName(locust) + ": " + text.Replace("\n", " | "));
                    })
                .EndSubCommand()
                .BeginSubCommand("copyorders")
                    .WithDescription("Copies the orders of the locust of the boat you sit in, look at or stand by, for /sailor pasteorders")
                    .HandleWith(args =>
                    {
                        IPlayer player = args.Caller.Player;
                        if (player == null) return Fail(args, "Only a player in the world can copy orders.");
                        EntitySailorLocust locust = PickLocust(api, player);
                        if (locust == null) return Fail(args, NoLocust);
                        string text = locust.WatchedAttributes.GetString("orders", "");
                        if (Orders.Parse(text).Count == 0) return Fail(args, "That locust has no orders yet.");
                        copied[player.PlayerUID] = text;
                        return Ok(args, "Copied: " + text.Replace("\n", " | ") + ". Now /sailor pasteorders by the next locust.");
                    })
                .EndSubCommand()
                .BeginSubCommand("pasteorders")
                    .WithDescription("Gives the orders copied with /sailor copyorders to the locust of the boat you sit in, look at or stand by")
                    .HandleWith(args =>
                    {
                        IPlayer player = args.Caller.Player;
                        if (player == null || !copied.TryGetValue(player.PlayerUID, out string text)) return Fail(args, "Nothing copied yet: /sailor copyorders by a locust first.");
                        EntitySailorLocust locust = PickLocust(api, player);
                        if (locust == null) return Fail(args, NoLocust);
                        FleetWatch.ApplyOrders(locust, text);
                        return Ok(args, "Orders given to the locust of " + BoatName(locust) + ": " + text.Replace("\n", " | "));
                    })
                .EndSubCommand()
                .BeginSubCommand("start")
                    .WithDescription("Sets sail: the locust of the boat you sit in, look at or stand by starts its round")
                    .HandleWith(args =>
                    {
                        EntitySailorLocust locust = PickLocust(api, args.Caller.Player);
                        if (locust == null) return Fail(args, NoLocust);
                        if (Orders.Parse(locust.WatchedAttributes.GetString("orders", "")).Count == 0) return Fail(args, "That locust has no orders yet.");
                        locust.SetRunning(true);
                        return Ok(args, "The locust of " + BoatName(locust) + " sets sail.");
                    })
                .EndSubCommand()
                .BeginSubCommand("stop")
                    .WithDescription("Drops anchor: the locust of the boat you sit in, look at or stand by stops where it is")
                    .HandleWith(args =>
                    {
                        EntitySailorLocust locust = PickLocust(api, args.Caller.Player);
                        if (locust == null) return Fail(args, NoLocust);
                        locust.SetRunning(false);
                        return Ok(args, "The locust of " + BoatName(locust) + " drops anchor.");
                    })
                .EndSubCommand()
                .BeginSubCommand("removebuoys")
                    .WithDescription("Takes every buoy out of the world; the docks stay. Says how many first: add 'confirm' to do it")
                    .WithArgs(api.ChatCommands.Parsers.OptionalWord("confirm"))
                    .HandleWith(args =>
                    {
                        var buoys = new List<Marker>();
                        foreach (Marker m in system.Markers.All) if (!m.Dock) buoys.Add(m);
                        if (!string.Equals(args[0] as string, "confirm", StringComparison.OrdinalIgnoreCase))
                            return Ok(args, buoys.Count + " buoy(s) would go, the docks stay. To do it: /sailor removebuoys confirm");
                        foreach (Marker m in buoys) RemoveMarker(system, m);
                        return Ok(args, "Removing " + buoys.Count + " buoy(s); one far away goes once its chunk is loaded. /sailor list shows what is left.");
                    })
                .EndSubCommand()
                .BeginSubCommand("fleet")
                    .WithDescription("Lists every boat under orders: where it is, whose it is, where it goes (also on the world map, layer \"Sailor Locust: boats\")")
                    .HandleWith(args =>
                    {
                        List<ShipView> all = system.Watch.All();
                        var sb = new StringBuilder();
                        sb.AppendLine(all.Count + " boat(s) under orders:");
                        foreach (ShipView v in all) sb.AppendLine(v.Title + " at " + (int)v.X + " " + (int)v.Z + ", " + v.Detail);
                        return Ok(args, sb.ToString());
                    })
                .EndSubCommand()
                .BeginSubCommand("route")
                    .WithDescription("Works out the long route between two docks or buoys and tells its length: /sailor route Capital to South Dock (names or numbers from /sailor list)")
                    .WithArgs(api.ChatCommands.Parsers.All("from to to"))
                    .HandleWith(args =>
                    {
                        // names may have spaces, so the two ends are split at " to "
                        string text = (args[0] as string ?? "").Trim();
                        int cut = text.IndexOf(" to ", StringComparison.OrdinalIgnoreCase);
                        if (cut < 0) return Fail(args, "Write it as: /sailor route Capital to South Dock (names or numbers from /sailor list)");
                        Marker a = PickStop(system, text.Substring(0, cut)), b = PickStop(system, text.Substring(cut + 4));
                        if (a == null || b == null) return Fail(args, "Unknown dock or buoy: see /sailor list.");
                        List<Vec2d> route = system.Ocean.FindRoute(a.X, a.Z, b.X, b.Z, out string how);
                        return Ok(args, how + ": " + route.Count + " points, " + (int)OceanGrid.Length(route) + " blocks (straight line " + (int)Math.Sqrt((a.X - b.X) * (double)(a.X - b.X) + (a.Z - b.Z) * (double)(a.Z - b.Z)) + ")");
                    })
                .EndSubCommand();
        }

        /// <summary>The orders each player copied with /sailor copyorders, by player uid (until the server stops).</summary>
        static readonly Dictionary<string, string> copied = new Dictionary<string, string>();

        const string NoLocust = "No sailor locust here: sit in its boat, look at the boat, or stand within 14 blocks of it.";

        /// <summary>The locust of the boat the player sits in; else of the boat (or locust) looked at; else the nearest within 14 blocks.</summary>
        static EntitySailorLocust PickLocust(ICoreServerAPI api, IPlayer player)
        {
            EntityPlayer me = player?.Entity;
            if (me == null) return null;
            Entity boat = me.MountedOn?.MountSupplier?.OnEntity;
            if (boat != null && api.World.GetEntityById(boat.WatchedAttributes.GetLong(EntitySailorLocust.LocustAttr)) is EntitySailorLocust aboard && aboard.Alive) return aboard;
            Entity looked = player.CurrentEntitySelection?.Entity;
            if (looked is EntitySailorLocust seen && seen.Alive) return seen;
            if (looked != null && api.World.GetEntityById(looked.WatchedAttributes.GetLong(EntitySailorLocust.LocustAttr)) is EntitySailorLocust ofLooked && ofLooked.Alive) return ofLooked;
            EntitySailorLocust best = null; double bestDist = 14 * 14;
            foreach (Entity e in api.World.GetEntitiesAround(me.Pos.XYZ, 14, 14, e => e is EntitySailorLocust && e.Alive))
            {
                double d = e.Pos.SquareDistanceTo(me.Pos.XYZ);
                if (d < bestDist) { bestDist = d; best = (EntitySailorLocust)e; }
            }
            return best;
        }

        static string BoatName(EntitySailorLocust locust) { return locust.Boat?.Code?.Path ?? "a boat"; }

        /// <summary>The one-line form of the command (stops split by |) as the orders text, one stop a line.</summary>
        public static string OrdersText(string line)
        {
            var parts = new List<string>();
            foreach (string part in (line ?? "").Split('|'))
            {
                string stop = part.Trim();
                if (stop.Length > 0) parts.Add(stop);
            }
            return string.Join("\n", parts);
        }

        /// <summary>Null when every stop is a dock or a buoy of the route this world has and the route is not too long; else what is wrong.</summary>
        public static string CheckOrders(SailorLocustSystem system, string text)
        {
            List<Stop> stops = Orders.Parse(text);
            if (stops.Count == 0) return "No stop given. Example: /sailor orders Capital; 60 | South Junction | Goodharbour Port; 60 | South Junction";
            if (stops.Count > GuiDialogSailingOrders.MaxStops) return "A route has " + GuiDialogSailingOrders.MaxStops + " stops at most (" + stops.Count + " given).";
            var unknown = new List<string>();
            foreach (Stop s in stops) if (system.Markers.Find(s.Name, 0, 0) == null && !unknown.Contains(s.Name)) unknown.Add(s.Name);
            return unknown.Count > 0 ? "Unknown dock or buoy: " + string.Join(", ", unknown) + " (see /sailor list)." : null;
        }

        /// <summary>The docks and buoys in the order /sailor list numbers them: docks first, then by name and place.</summary>
        static List<Marker> Listed(SailorLocustSystem system)
        {
            var list = new List<Marker>(system.Markers.All);
            list.Sort((a, b) =>
            {
                int c = (a.Dock ? 0 : 1).CompareTo(b.Dock ? 0 : 1);
                if (c == 0) c = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                if (c == 0) c = a.X.CompareTo(b.X);
                return c != 0 ? c : a.Z.CompareTo(b.Z);
            });
            return list;
        }

        static string Describe(Marker m)
        {
            string kind = m.Dock ? "dock" : m.Role == Marker.RoleWait ? "buoy (waiting area)" : m.Role == Marker.RoleExit ? "buoy (way out)" : m.Role == Marker.RoleEntry ? "buoy (way in)" : "buoy";
            return kind + " \"" + m.Name + "\" at " + m.X + " " + m.Y + " " + m.Z;
        }

        /// <summary>A number from /sailor list, or a name: any dock or buoy of that name, the nearest to the point.</summary>
        static Marker Pick(SailorLocustSystem system, string text, double nearX, double nearZ)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0) return null;
            if (int.TryParse(text, out int n))
            {
                List<Marker> listed = Listed(system);
                return n >= 1 && n <= listed.Count ? listed[n - 1] : null;
            }
            Marker best = null; double bestDist = double.MaxValue;
            foreach (Marker m in system.Markers.All)
            {
                if (!string.Equals(m.Name, text, StringComparison.OrdinalIgnoreCase)) continue;
                double dx = m.X - nearX, dz = m.Z - nearZ, d = dx * dx + dz * dz;
                if (d < bestDist) { bestDist = d; best = m; }
            }
            return best;
        }

        /// <summary>A stop as a boat reads it (a port's name is its docks), or a number from /sailor list.</summary>
        static Marker PickStop(SailorLocustSystem system, string text)
        {
            text = (text ?? "").Trim();
            return int.TryParse(text, out _) ? Pick(system, text, 0, 0) : system.Markers.Find(text, 0, 0);
        }

        /// <summary>
        /// Takes a dock or buoy out of the world: the block goes (its block entity then leaves the registry) and the
        /// registry forgets it in any case. A block whose chunk is not loaded is loaded first.
        /// </summary>
        static void RemoveMarker(SailorLocustSystem system, Marker m)
        {
            ICoreServerAPI api = system.sapi;
            var pos = new BlockPos(m.X, m.Y, m.Z, 0);
            Action gone = () =>
            {
                Block block = api.World.BlockAccessor.GetBlock(pos);
                if (block?.Code?.Domain == SailorLocustSystem.Domain) api.World.BlockAccessor.SetBlock(0, pos);
                system.Markers.Remove(pos);
                api.Logger.Notification("[sailorlocust] removed by command: " + Describe(m));
            };
            if (api.World.BlockAccessor.GetChunkAtBlockPos(pos) != null) { gone(); return; }
            int cx = m.X / GlobalConstants.ChunkSize, cz = m.Z / GlobalConstants.ChunkSize;
            api.WorldManager.LoadChunkColumnPriority(cx, cz, cx, cz, new ChunkLoadOptions { OnLoaded = () => api.Event.RegisterCallback(_ => gone(), 20) });
        }
    }
}
