using System;
using Sandbox.Npcs;
using Sandbox.ModelEditor.Nodes;

namespace Source1.Tf2;

/// <summary>Shared construction, upgrades, team damage and maintenance for Engineer buildings.</summary>
public abstract partial class Building : Component, Component.IDamageable, Component.IPressable, ITf2Building
{
	/// <summary>Who built it: Sandbox's spawner, or the Engineer whose Construction PDA placed it.</summary>
	protected internal Connection Builder { get; internal set; }

	/// <summary>Whether the Engineer can pack it up with the wrench: built, not upgrading and not sapped.</summary>
	internal bool CanPickUp => Health > 0 && !Constructing && !Sapped;

	protected override void OnStart()
	{
		// Sandbox sets Ownable before spawning the prefab. Other games may not define it.
		if ( !Networking.IsHost ) return;
		var type = Game.TypeLibrary.GetType<Component>( "Ownable" );
		if ( type is not null && Components.Get( type.TargetType ) is { } ownable )
			Builder = type.GetProperty( "Owner" )?.GetValue( ownable ) as Connection;
	}

	public virtual Vector3 EyePosition => WorldPosition + Vector3.Up * 32;
	protected virtual bool Shielded => false;
	/// <summary>The building's block in TF2's scripts/objects.txt, such as OBJ_SENTRYGUN.</summary>
	protected abstract string ObjectName { get; }
	/// <summary>Its objects.txt stats; the fallbacks are TF2's shipped values, for when the file can't be read.</summary>
	internal BuildingData Data => BuildingData.Get( ObjectName, new BuildingData( 20, 100, 200, 1.5f, null ) );
	protected virtual float BuildTime => Data.BuildTime;
	int UpgradeCost => Math.Max( 1, Data.UpgradeCost );
	protected abstract string ModelName { get; }
	protected virtual string SapperModel => Label;
	protected virtual string ExplosionSound => Data.ExplodeSound;
	protected abstract string Label { get; }
	protected abstract string DamageEffect { get; }
	protected virtual string DamageAttachment => "build_point_0";
	protected virtual string Idle => "ref";
	protected virtual string AssemblyClip => Level == 1 ? "build" : "upgrade";
	protected virtual (string, bool)[] Sequences => [(Idle, true)];
	(string, bool)[] _sequences;
	protected virtual void ConfigureAnimation( Dictionary<string, IReadOnlyList<string>> layers ) { }
	protected virtual void AnimateActive() { }
	protected virtual void OnBuilt() { }
	protected virtual void OnUpgradeChanged() { }
	protected virtual void OnDowngraded() { }
	/// <summary>Refills the building's ammo from up to <paramref name="metal"/> of the Engineer's metal, returning what it used.</summary>
	protected virtual int Resupply( int metal ) => 0;
	/// <summary>Health one wrench hit repairs, at <see cref="HealthPerMetal"/> (TF2 wiki: 102 at 3 a metal; teleporters 100 at 5).</summary>
	protected virtual float RepairPerHit => 102;
	protected virtual float HealthPerMetal => 3;
	/// <summary>Metal one wrench hit puts into an upgrade (TF2 wiki).</summary>
	const int UpgradePerHit = 25;
	protected virtual string Status => $"{Label} (level {Level})";
	protected abstract void Think();

	internal static EntityDefinition Prefab<T>( string name, string title, string model, string preview, string clip, Vector3 size, bool blue, Action<T> setup = null ) where T : Building, new()
		=> new( "tf2", EntityKind.Building, blue ? name + "_blu" : name, $"{title} ({(blue ? "BLU" : "RED")})", $"models/buildables/{preview}.mdl", clip )
		{
			ModelPath = $"models/buildables/{model}.mdl",
			Build = p =>
			{
				p.Root.NetworkMode = NetworkMode.Object;
				p.AddModel( p.Root, bones: true );
				var building = p.Root.AddComponent<T>();
				building.Blue = blue;
				building.Renderer = p.Renderer;
				setup?.Invoke( building );
				var box = p.Root.AddComponent<BoxCollider>();
				box.Center = Vector3.Up * (size.z / 2);
				box.Scale = size;
			}
		};

	public enum BuildingState { Constructing, Upgrading, Searching, Attacking }

	[Property] public SkinnedModelRenderer Renderer { get; set; }
	[Sync( SyncFlags.FromHost )] public float Health { get; private set; } = 1;
	public virtual float MaxHealth => Level switch { 1 => 150, 2 => 180, _ => 216 };
	/// <summary>The highest level the wrench can upgrade it to.</summary>
	protected virtual int MaxLevel => 3;
	/// <summary>The model's skin for its team: 0 RED, 1 BLU.</summary>
	protected virtual int Skin => Blue ? 1 : 0;
	[Sync( SyncFlags.FromHost )] bool BlueTeam { get; set; }

	/// <summary>
	/// Whether the building is on BLU. It can be switched in Sandbox's inspector: the host then unpairs, unsaps and
	/// retargets it, and every client changes its skin, beams and effects. The team decides the skin: a skin picked in
	/// the inspector snaps back to the team's.
	/// </summary>
	[Property, ClientEditable, Title( "BLU team" )]
	public bool Blue
	{
		get => BlueTeam;
		set
		{
			if ( BlueTeam == value ) return;
			BlueTeam = value;
			if ( Networking.IsHost && Health > 0 && GameObject.IsValid() && GameObject.Enabled ) ChangeTeam();
		}
	}

	bool? _shownBlue;

	/// <summary>On the host, after <see cref="Blue"/> changes.</summary>
	protected virtual void OnTeamChanged() { }
	/// <summary>On every client, once the new team has arrived.</summary>
	protected virtual void OnTeamShown() { }

	void ChangeTeam()
	{
		Sapper = null;
		_spy = null;
		OnTeamChanged();
	}

	void ShowTeam()
	{
		var first = _shownBlue is null;
		_shownBlue = Blue;
		if ( first ) return;
		if ( _sapperModel.IsValid() ) _sapperModel.Destroy();
		_sapperTimer?.Stop();
		_sapperTimer = null;
		_damageStage = -1;
		OnTeamShown();
	}
	[Sync( SyncFlags.FromHost )] public int Level { get; private set; } = 1;
	[Sync( SyncFlags.FromHost )] public BuildingState State { get; protected set; }
	[Sync( SyncFlags.FromHost )] public float Progress { get; private set; }
	[Sync( SyncFlags.FromHost )] public int UpgradeMetal { get; private set; }
	protected bool Constructing => State is BuildingState.Constructing or BuildingState.Upgrading;
	TimeUntil _nextService, _assisted, _nextRequest;
	// Construction events follow the sampled build progress, including wrench assistance.
	protected readonly AnimationPlayer _animation = new() { UseBlendGrids = true, PlaysEventSound = _ => false };
	Model _animatedModel;
	int _modelLevel, _damageStage;
	bool _assemblyModel;
	GameObject _smoke;
	SourceModelSequenceData.Event[] _assemblyEvents = [];
	int _nextAssemblyEvent;
	bool _firstSample;

	internal Disposition DispositionOf( GameObject actor ) => Tf2Teams.DispositionOf( Blue, actor );

	public void OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || Health <= 0 || !float.IsFinite( damage.Damage ) || damage.Damage <= 0 ) return;
		if ( DispositionOf( damage.Attacker ) == Disposition.Friendly ) return;
		Health = Math.Max( 0, Health - damage.Damage * (Shielded ? 0.34f : 1) );
		if ( Health > 0 ) return;
		Demolish();
	}

	/// <summary>Blows it up. Host only.</summary>
	internal void Demolish()
	{
		Health = 0;
		ShowDestruction( WorldPosition, ExplosionSound );
		foreach ( var piece in Renderer.Model?.GetData<ModelBreakPiece[]>() ?? [] )
		{
			var model = Model.Load( piece.Model );
			if ( !model.IsValid() || model.IsError ) continue;
			var go = new GameObject( false, "Building debris" ) { WorldTransform = WorldTransform };
			go.Tags.Add( "debris" );
			var gib = go.AddComponent<Gib>();
			gib.Model = model;
			gib.MaterialGroup = Renderer.MaterialGroup;
			gib.FadeTime = 30;
			go.Enabled = true;
			if ( go.GetComponent<Rigidbody>() is { } body )
				body.Velocity = new Vector3( Game.Random.Float( -0.5f, 0.5f ), Game.Random.Float( -0.5f, 0.5f ), Game.Random.Float( 0.75f, 1.25f ) ).Normal * Game.Random.Float( 100, 450 );
			go.NetworkSpawn();
		}
		GameObject.Destroy();
	}

	protected override void OnUpdate()
	{
		if ( Health <= 0 ) return;
		if ( Networking.IsHost )
		{
			if ( Sapped ) Drain();
			else if ( !Constructing ) Think();
		}
		if ( Health <= 0 ) return;
		if ( Networking.IsHost && Constructing && !Sapped )
		{
			var duration = State == BuildingState.Upgrading ? Data.UpgradeDuration : BuildTime;
			var step = Math.Min( 1 - Progress, Time.Delta * (_assisted > 0 && Level == 1 ? 2 : 1) / duration );
			Progress += step;
			if ( State == BuildingState.Constructing ) Health = Math.Min( MaxHealth, Health + step * (MaxHealth - 1) );
			if ( Progress >= 1 )
			{
				if ( State == BuildingState.Constructing ) Health = MathF.Round( Health, 3 );
				State = BuildingState.Searching;
				OnBuilt();
			}
		}
		Animate();
	}

	void Animate()
	{
		if ( !Renderer.IsValid() ) return;
		if ( _modelLevel != Level || _assemblyModel != Constructing )
		{
			_modelLevel = Level;
			_assemblyModel = Constructing;
			_animation.Dispose();
			var loader = Renderer.GetComponent<MountedModel>();
			var path = $"models/buildables/{ModelName}.mdl";
			if ( loader.ModelPath != path ) loader.ChangeModel( path );
		}
		var model = Renderer.Model;
		if ( !Renderer.Enabled || !model.IsValid() ) return;
		var clip = AssemblyClip;
		if ( _animatedModel != model )
		{
			_animatedModel = model;
			_sequences = Sequences;
			_damageStage = -1;
			_nextAssemblyEvent = 0;
			_firstSample = true;
			_assemblyEvents = Constructing && clip is not null ? ModelSequences.Of( model ).Get( clip )?.Events.OrderBy( e => e.Cycle ).ToArray() ?? [] : [];
			_animation.Dispose();
			_animation.TimeControlledOverlay = "assembly";
			var layers = new Dictionary<string, IReadOnlyList<string>>();
			if ( Constructing && clip is not null ) layers["assembly"] = [clip];
			ConfigureAnimation( layers );
			_animation.OverlayLayers = layers;
		}
		if ( _shownBlue != Blue ) ShowTeam();
		var skin = model.GetMaterialGroupName( Math.Min( Skin, model.MaterialGroupCount - 1 ) );
		if ( Renderer.MaterialGroup != skin ) Renderer.MaterialGroup = skin;
		if ( Sapped && !Application.IsDedicatedServer ) ShowSapper();
		if ( !Application.IsDedicatedServer ) UpdateDamageEffect();
		if ( !_animation.Ensure( Renderer, _sequences, Idle ) ) return;
		if ( Constructing && clip is not null )
		{
			_animation.SampleOverlay( clip, Progress );
			while ( _nextAssemblyEvent < _assemblyEvents.Length && _assemblyEvents[_nextAssemblyEvent].Cycle <= Progress )
				ApplyAssemblyEvent( _assemblyEvents[_nextAssemblyEvent++] );
			_firstSample = false;
		}
		else if ( !Constructing ) AnimateActive();
		_animation.Tick();
	}

	void ApplyAssemblyEvent( SourceModelSequenceData.Event evt )
	{
		// Restore bodygroups through the current cycle on join. Only newly crossed events make sound.
		switch ( evt.Name )
		{
			case "AE_CL_ENABLE_BODYGROUP":
			case "AE_CL_DISABLE_BODYGROUP":
				Renderer.SetBodyGroup( evt.Options, evt.Name == "AE_CL_ENABLE_BODYGROUP" ? 1 : 0 );
				break;
			case "AE_CL_BODYGROUP_SET_VALUE":
				if ( evt.Options.Split( ' ', StringSplitOptions.RemoveEmptyEntries ) is [var group, var value] && int.TryParse( value, out var index ) )
					Renderer.SetBodyGroup( group, index );
				break;
			default:
				if ( !_firstSample && !Application.IsDedicatedServer && Sounds.IsSoundEvent( evt ) && Sounds.Sound( evt.Options, "tf2" ) is { } sound )
					GameObject.PlaySound( sound );
				break;
		}
	}

	void UpdateDamageEffect()
	{
		var stage = Constructing ? 0 : (Health / MaxHealth) switch { < 0.25f => 4, < 0.45f => 3, < 0.65f => 2, < 0.85f => 1, _ => 0 };
		if ( stage == _damageStage ) return;
		_damageStage = stage;
		if ( _smoke.IsValid() ) ITemporaryEffect.DisableLoopingEffects( _smoke );
		if ( stage > 0 && Renderer.GetAttachmentObject( DamageAttachment ) is { } attachment )
			_smoke = MountedEffects.Attach( $"{DamageEffect}_{stage}", attachment, "tf2" );
	}

	bool CanService( PlayerController player )
	{
		if ( !player.IsValid() ) return false;
		if ( Tf2Teams.HasTeam( player ) ) return Tf2Teams.IsBlue( player ) == Blue;
		return player.GetComponent<BaseInventoryComponent>()?.ActiveItem is Melee { IsWrench: true } wrench ? wrench.Blue == Blue : !Blue;
	}

	bool CanPressPlayer( IPressable.Event e ) =>
		e.Source?.GameObject?.GetComponentInParent<PlayerController>() is { } player ? CanService( player ) : !Blue;

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => !CanPressPlayer( e ) ? null : new IPressable.Tooltip(
		Constructing ? $"Building level {Level} ({Progress:P0})" : Health < MaxHealth ? $"Repair {Label} ({Health:0}/{MaxHealth})"
		: Level < MaxLevel ? $"Upgrade {Label} ({UpgradeMetal}/{UpgradeCost})" : Status, "build", null );

	bool IPressable.CanPress( IPressable.Event e ) => CanPressPlayer( e );
	bool IPressable.Press( IPressable.Event e ) => Service( e );
	bool IPressable.Pressing( IPressable.Event e ) => Service( e );

	bool Service( IPressable.Event e )
	{
		if ( _nextRequest <= 0 )
		{
			_nextRequest = 0.1f;
			RequestService( e.Source.GameObject );
		}
		return true;
	}

	[Rpc.Host]
	void RequestService( GameObject source )
	{
		var player = source?.GetComponentInParent<PlayerController>();
		if ( !player.IsValid() ) return;
		if ( Rpc.Caller != Connection.Local && player.Network.Owner != Rpc.Caller ) return;
		Wrench( player );
	}

	internal bool Repair( GameObject attacker, float amount )
	{
		if ( !Networking.IsHost || Constructing || Sapped || Health <= 0 || Health >= MaxHealth || amount <= 0 ) return false;
		if ( DispositionOf( attacker ) != Sandbox.Npcs.Disposition.Friendly ) return false;
		Health = System.Math.Min( Health + amount * (Shielded ? 0.34f : 1), MaxHealth );
		ServiceEffect( EyePosition, true, "nutsnbolts_repair" );
		return true;
	}

	internal void Wrench( PlayerController player ) => Wrench( player.GameObject, player.EyeTransform.Position );

	internal void Wrench( GameObject wielder, Vector3 eye )
	{
		// Players service their own team's buildings; TF2 characters go by team like everything else.
		var player = wielder.IsValid() ? wielder.GetComponent<PlayerController>() : null;
		var friendly = wielder.IsValid() && (player.IsValid() ? CanService( player ) : DispositionOf( wielder ) == Disposition.Friendly);
		if ( !Networking.IsHost || !friendly || _nextService > 0 || State == BuildingState.Upgrading ) return;
		var point = EyePosition;
		if ( eye.Distance( point ) > 96 ) return;
		var trace = Scene.Trace.Ray( eye, point ).IgnoreGameObjectHierarchy( wielder ).WithoutTags( "trigger" ).Run();
		if ( trace.Hit && !trace.GameObject.IsDescendant( GameObject ) && trace.GameObject != GameObject ) return;
		_nextService = 0.8f;
		var contact = trace.EndPosition;
		if ( State == BuildingState.Constructing )
		{
			ServiceEffect( contact, true, null );
			_assisted = 1;
			return;
		}
		// A hit repairs first, then refills ammo, then upgrades, each paid for with the Engineer's metal (TF2 wiki).
		// TF2 characters carry no metal, so their wrench works for free.
		var rules = Tf2Teams.Rules;
		int Take( int amount ) => player.IsValid() ? rules.TakeMetal( player, amount ) : Math.Max( amount, 0 );
		string particle = null;
		var spent = 0;
		if ( Health < MaxHealth )
		{
			var heal = Math.Min( MaxHealth - Health, RepairPerHit * ItemAttributes.HookCarried( wielder, "mult_repair_value", 1, activeOnly: true ) );
			var cost = (int)MathF.Ceiling( heal / HealthPerMetal );
			var paid = Take( cost );
			if ( paid > 0 )
			{
				Health = Math.Min( MaxHealth, Health + Math.Min( heal, paid * HealthPerMetal ) * (Shielded ? 0.34f : 1) );
				particle = "nutsnbolts_repair";
				spent += paid;
			}
		}
		var ammo = Resupply( player.IsValid() ? rules.MetalOf( player ) : int.MaxValue );
		if ( ammo > 0 ) spent += Take( ammo );
		if ( Health >= MaxHealth && Level < MaxLevel && Take( UpgradePerHit ) is var metal and > 0 )
		{
			particle = "nutsnbolts_upgrade";
			SetUpgrade( Level, UpgradeMetal + metal );
			OnUpgradeChanged();
			spent += metal;
		}
		ServiceEffect( contact, spent > 0, particle );
	}

	protected void SetUpgrade( int level, int metal )
	{
		UpgradeMetal = metal % UpgradeCost;
		var next = level + metal / UpgradeCost;
		if ( next <= Level ) return;
		Level = next;
		Health = MaxHealth;
		Progress = 0;
		State = BuildingState.Upgrading;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowDestruction( Vector3 origin, string soundName )
	{
		if ( Application.IsDedicatedServer ) return;
		MountedEffects.Spawn( "ExplosionCore_buildings", new Transform( origin ), "tf2" );
		if ( Sounds.Sound( soundName, "tf2" ) is { } sound ) Sound.Play( sound, origin );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ServiceEffect( Vector3 contact, bool useful, string particle )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( particle is not null ) MountedEffects.Spawn( particle, new Transform( contact ), "tf2" );
		var name = useful ? "Weapon_Wrench.HitBuilding_Success" : "Weapon_Wrench.HitBuilding_Failure";
		if ( Sounds.Sound( name, "tf2" ) is { } sound ) Sound.Play( sound, contact );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	protected void PlaySound( string name )
	{
		if ( !Application.IsDedicatedServer && Sounds.Sound( name, "tf2" ) is { } sound ) Sound.Play( sound, WorldPosition );
	}

	protected override void OnDestroy()
	{
		_sapperTimer?.Stop();
		_animation.Dispose();
		base.OnDestroy();
	}
}
