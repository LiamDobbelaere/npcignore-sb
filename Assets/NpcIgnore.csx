//
// NPC Ignore - per-player notarget for Sandbox mode.
//
// NPCs treat the chosen players as neutral, so they never pick them as a target, while everyone
// else is attacked as normal. It uses the engine's NPC relationships:
// BaseNpc.SetRelationship( player, Disposition.Neutral ). The global "npc_notarget" convar does
// the same for every player at once.
//
// Admins use the "NPC Ignore" toolgun mode: click a player to toggle them, right-click to toggle
// yourself. The tool's settings panel lists everyone on the list, online or not, with buttons to
// pick an entry and remove it. The host checks the permission, remembers players by SteamId in
// data/npc_ignore.json, and keeps every NPC in the scene up to date, so the setting survives
// respawns, reconnects and restarts.
//
// Script limits that shaped this file: scripts can't declare [ConCmd]s, can't use the context
// menu builder, can't read SteamId's numeric value (its string form is fine), can't have mutable
// static fields, and can't derive from the generic GameObjectSystem<T>.
//

using Sandbox.Npcs;

/// <summary>
/// Keeps every NPC in the scene neutral towards the players on the ignore list. Host only.
/// </summary>
public sealed class NpcIgnoreSystem : GameObjectSystem
{
	/// <summary>
	/// Put on ignored players by the host, so everyone can tell who is ignored.
	/// </summary>
	public const string IgnoredTag = "npc_ignored";

	const string SaveFile = "npc_ignore.json";

	/// <summary>
	/// SteamId (as a string) to the player's last known name, for everyone NPCs ignore. The name
	/// lets the list show players who are offline. Only the host's copy counts.
	/// </summary>
	static readonly Dictionary<string, string> Ignored = Load();

	/// <summary>
	/// Which player objects we made each NPC neutral towards, so we can undo exactly that.
	/// </summary>
	readonly Dictionary<BaseNpc, HashSet<GameObject>> _applied = new();

	RealTimeSince _sinceRefresh;

	public NpcIgnoreSystem( Scene scene ) : base( scene )
	{
		// Spelled out in full: in scripts a bare "Stage" resolves to Sandbox.Rendering.Stage.
		// An exception here breaks loading the whole scene, so it's caught and logged instead.
		try
		{
			Listen( GameObjectSystem.Stage.FinishUpdate, 10, Refresh, "NpcIgnore.Refresh" );
		}
		catch ( Exception e )
		{
			Log.Error( $"NPC Ignore: couldn't start, NPCs will not ignore anyone. {e.Message}" );
		}
	}

	static Dictionary<string, string> Load()
	{
		try
		{
			return FileSystem.Data.ReadJsonOrDefault( SaveFile, new Dictionary<string, string>() ) ?? new Dictionary<string, string>();
		}
		catch ( Exception e )
		{
			Log.Warning( $"NPC Ignore: couldn't read {SaveFile}, starting with an empty list. {e.Message}" );
			return new Dictionary<string, string>();
		}
	}

	static void Save() => FileSystem.Data.WriteJson( SaveFile, Ignored );

	/// <summary>
	/// Re-applies the list a few times a second. This picks up NPCs spawned later and players who
	/// respawned as a new GameObject.
	/// </summary>
	void Refresh()
	{
		if ( !Networking.IsHost ) return;
		if ( _sinceRefresh < 0.25f ) return;
		_sinceRefresh = 0;

		var ignoredPlayers = new HashSet<GameObject>();
		var renamed = false;

		foreach ( var player in Scene.GetAllComponents<Player>() )
		{
			var owner = player.Network.Owner;
			var id = owner is null ? null : IdOf( owner );
			var ignored = id is not null && Ignored.ContainsKey( id );

			if ( player.Tags.Has( IgnoredTag ) != ignored )
				player.Tags.Set( IgnoredTag, ignored );

			if ( !ignored ) continue;

			ignoredPlayers.Add( player.GameObject );

			if ( Ignored[id] != owner.DisplayName )
			{
				Ignored[id] = owner.DisplayName;
				renamed = true;
			}
		}

		if ( renamed ) Save();

		foreach ( var npc in Scene.GetAllComponents<BaseNpc>() )
		{
			if ( !_applied.TryGetValue( npc, out var applied ) )
			{
				applied = new HashSet<GameObject>();
				_applied[npc] = applied;
			}

			var changed = false;

			foreach ( var go in ignoredPlayers )
			{
				if ( !applied.Add( go ) ) continue;
				npc.SetRelationship( go, Disposition.Neutral, 0 );
				changed = true;
			}

			foreach ( var go in applied.Where( go => !ignoredPlayers.Contains( go ) ).ToArray() )
			{
				npc.ClearRelationship( go );
				applied.Remove( go );
			}

			if ( changed ) Forget( npc );
		}

		foreach ( var gone in _applied.Keys.Where( npc => !npc.IsValid() ).ToArray() )
			_applied.Remove( gone );
	}

	/// <summary>
	/// Make an NPC drop what it currently sees, so one already chasing an ignored player stops
	/// at once instead of at its next scan. Disabling the senses layer clears its results.
	/// </summary>
	static void Forget( BaseNpc npc )
	{
		var senses = npc.Senses;
		if ( senses is null || !senses.Enabled ) return;

		senses.Enabled = false;
		senses.Enabled = true;
	}

	static string IdOf( Connection connection ) => connection.SteamId.ToString();

	/// <summary>
	/// Turns ignore on or off for a connected player. Host only: clients go through <see cref="NpcIgnoreTool"/>.
	/// </summary>
	public static void SetIgnored( Connection player, bool ignored )
	{
		var id = IdOf( player );

		if ( ignored )
		{
			if ( Ignored.ContainsKey( id ) ) return;
			Ignored[id] = player.DisplayName;
		}
		else if ( !Ignored.Remove( id ) )
		{
			return;
		}

		Save();
		Log.Info( $"NPC Ignore: NPCs {(ignored ? "now ignore" : "no longer ignore")} {player.DisplayName}" );
	}

	/// <summary>
	/// Takes a SteamId off the list, whether or not that player is connected. Host only.
	/// Returns the player's last known name, or null if they weren't on the list.
	/// </summary>
	public static string Remove( string steamId )
	{
		if ( !Ignored.Remove( steamId, out var name ) ) return null;

		Save();
		Log.Info( $"NPC Ignore: NPCs no longer ignore {name} ({steamId})" );
		return name;
	}

	public static bool IsIgnored( Connection player ) => Ignored.ContainsKey( IdOf( player ) );

	/// <summary>
	/// The ignored SteamIds, sorted by name. Pairs with <see cref="ListNames"/>.
	/// </summary>
	public static string[] ListIds() => Ignored.OrderBy( x => x.Value, StringComparer.OrdinalIgnoreCase ).Select( x => x.Key ).ToArray();

	/// <summary>
	/// Display lines for the ignored players, in the same order as <see cref="ListIds"/>.
	/// </summary>
	public static string[] ListNames()
	{
		// A lambda, not Select( IdOf ): scripts don't support static method groups.
		var online = Connection.All.Select( c => IdOf( c ) ).ToHashSet();

		return Ignored.OrderBy( x => x.Value, StringComparer.OrdinalIgnoreCase )
			.Select( x => online.Contains( x.Key ) ? x.Value : $"{x.Value} (offline)" )
			.ToArray();
	}

	public static bool IsAdmin( Connection connection )
	{
		return connection is not null && (connection.IsHost || Permissions.Has( connection, Permissions.Admin ));
	}
}

/// <summary>
/// Toolgun mode: aim at a player and click to make NPCs ignore them, or right-click for yourself.
/// The settings panel lists everyone ignored, with buttons to remove entries. Admin only; the host checks.
/// </summary>
[Title( "NPC Ignore" ), Icon( "visibility_off" ), ClassName( "npcignore" ), Group( "#tool.group.tools" )]
public sealed class NpcIgnoreTool : ToolMode
{
	public override string Description => "Choose which players NPCs ignore. Admins only.";

	/// <summary>
	/// Tools skip players by default. This one is all about players.
	/// </summary>
	public override IEnumerable<string> TraceIgnoreTags => Array.Empty<string>();

	public override bool TraceHitboxes => true;

	/// <summary>
	/// The host's list as this client last heard it: SteamIds and the matching display lines.
	/// </summary>
	readonly List<string> _ids = new();
	readonly List<string> _names = new();

	int _selected;
	RealTimeSince _sinceListRequest = 10;

	/// <summary>
	/// Everyone NPCs ignore. The settings panel shows read-only text on one wrapped line, so it's a
	/// comma-separated list.
	/// </summary>
	[Property, ReadOnly, Title( "Ignored players" )]
	public string IgnoredPlayers => _names.Count == 0 ? "Nobody" : string.Join( ", ", _names );

	/// <summary>
	/// The entry "Remove selected" takes off the list. Previous and Next move it.
	/// </summary>
	[Property, ReadOnly, Title( "Selected" )]
	public string SelectedPlayer => _names.Count == 0 ? "-" : $"{_names[_selected]}  ({_selected + 1} of {_names.Count})";

	[Button( "Previous", "keyboard_arrow_up" )]
	public void SelectPrevious()
	{
		if ( _ids.Count == 0 ) return;
		_selected = (_selected + _ids.Count - 1) % _ids.Count;
	}

	[Button( "Next", "keyboard_arrow_down" )]
	public void SelectNext()
	{
		if ( _ids.Count == 0 ) return;
		_selected = (_selected + 1) % _ids.Count;
	}

	[Button( "Remove selected", "delete" )]
	public void RemoveSelected()
	{
		if ( _selected < 0 || _selected >= _ids.Count ) return;
		RequestRemove( _ids[_selected] );
	}

	protected override void OnStart()
	{
		base.OnStart();

		RegisterAction( ToolInput.Primary, () => "Toggle player", ToggleAimed );
		RegisterAction( ToolInput.Secondary, () => "Toggle yourself", ToggleSelf );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();

		// Keep the list fresh while the tool is out, for changes made by other admins.
		if ( IsProxy || _sinceListRequest < 2f ) return;
		_sinceListRequest = 0;
		RequestList();
	}

	void ToggleAimed()
	{
		var select = TraceSelect();
		var target = select.GameObject?.GetComponentInParent<Player>();

		if ( target is null )
		{
			ShootFailEffects( select );
			return;
		}

		ShootEffects( select );
		Toggle( target.GameObject );
	}

	void ToggleSelf()
	{
		if ( Player is null ) return;
		Toggle( Player.GameObject );
	}

	/// <summary>
	/// Whether the caller of the current host RPC is an admin. If not, they're told so and it's logged.
	/// </summary>
	bool CallerIsAdmin()
	{
		var caller = Rpc.Caller ?? Connection.Local;
		if ( NpcIgnoreSystem.IsAdmin( caller ) ) return true;

		Log.Warning( $"NPC Ignore: {caller?.DisplayName} isn't an admin" );
		Notify( "block", "Only admins can use NPC Ignore", NoticeError );
		return false;
	}

	[Rpc.Host]
	void Toggle( GameObject target )
	{
		if ( !CallerIsAdmin() ) return;

		var owner = target?.GetComponent<Player>()?.Network.Owner;
		if ( owner is null ) return;

		var ignored = !NpcIgnoreSystem.IsIgnored( owner );
		NpcIgnoreSystem.SetIgnored( owner, ignored );
		ReceiveList( NpcIgnoreSystem.ListIds(), NpcIgnoreSystem.ListNames() );

		var self = owner == (Rpc.Caller ?? Connection.Local);
		var who = self ? "you" : owner.DisplayName;

		if ( ignored ) Notify( "visibility_off", $"NPCs now ignore {who}", NoticeOn );
		else Notify( "visibility", $"NPCs can target {who} again", NoticeOff );
	}

	[Rpc.Host]
	void RequestRemove( string steamId )
	{
		if ( !CallerIsAdmin() ) return;

		var name = NpcIgnoreSystem.Remove( steamId );
		ReceiveList( NpcIgnoreSystem.ListIds(), NpcIgnoreSystem.ListNames() );

		if ( name is not null )
			Notify( "visibility", $"Removed {name} from the ignore list", NoticeOff );
	}

	// Notice kinds. Plain ints: scripts can't declare nested enums.
	const int NoticeOn = 0, NoticeOff = 1, NoticeError = 2;

	/// <summary>
	/// A toast in the corner of the screen of whoever holds this tool, in Sandbox's own notice style.
	/// </summary>
	[Rpc.Owner]
	void Notify( string icon, string text, int kind )
	{
		var colour = kind switch
		{
			NoticeOn => new Color( 0.45f, 1f, 0.2f ),
			NoticeError => new Color( 1f, 0.3f, 0.3f ),
			_ => Color.White,
		};

		Sandbox.UI.Notices.AddNotice( icon, colour, text, 3f );
	}

	/// <summary>
	/// Shown under the tool's hints: whether NPCs ignore you, and how many are on the list.
	/// </summary>
	public override ToolStatus? Status
	{
		get
		{
			var self = Player.IsValid() && Player.Tags.Has( NpcIgnoreSystem.IgnoredTag )
				? "NPCs ignore you"
				: "NPCs can target you";

			return new ToolStatus( self, $"{_ids.Count} on the ignore list", null );
		}
	}

	[Rpc.Host]
	void RequestList()
	{
		// Sent every 2s while the tool is out, so a non-admin is refused without a log line or toast.
		if ( !NpcIgnoreSystem.IsAdmin( Rpc.Caller ?? Connection.Local ) ) return;
		ReceiveList( NpcIgnoreSystem.ListIds(), NpcIgnoreSystem.ListNames() );
	}

	/// <summary>
	/// The host's answer. Keeps the same player selected if they're still on the list.
	/// </summary>
	[Rpc.Owner]
	void ReceiveList( string[] ids, string[] names )
	{
		var selectedId = _selected >= 0 && _selected < _ids.Count ? _ids[_selected] : null;

		_ids.Clear();
		_ids.AddRange( ids );
		_names.Clear();
		_names.AddRange( names );

		var index = selectedId is null ? -1 : _ids.IndexOf( selectedId );
		_selected = index >= 0 ? index : Math.Clamp( _selected, 0, Math.Max( 0, _ids.Count - 1 ) );
	}
}
