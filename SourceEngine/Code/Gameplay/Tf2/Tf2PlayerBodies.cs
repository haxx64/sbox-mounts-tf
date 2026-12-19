using System;

namespace Source1.Tf2;

/// <summary>TF2's nine classes by name, for disguises and class models.</summary>
public static class Tf2ClassNames
{
	public sealed record Info( string Id, string Title );

	// A property, not a static field: hotloading keeps static fields.
	public static Info[] All =>
	[
		new( "scout", "Scout" ), new( "soldier", "Soldier" ), new( "pyro", "Pyro" ),
		new( "demo", "Demoman" ), new( "heavy", "Heavy" ), new( "engineer", "Engineer" ),
		new( "medic", "Medic" ), new( "sniper", "Sniper" ), new( "spy", "Spy" ),
	];

	/// <summary>A class by id or title, such as "demo" or "Demoman", or null.</summary>
	public static Info Find( string id ) => string.IsNullOrEmpty( id ) ? null : All.FirstOrDefault( x => x.Id.Equals( id, StringComparison.OrdinalIgnoreCase )
		|| x.Title.Equals( id, StringComparison.OrdinalIgnoreCase ) );
}

/// <summary>
/// Every client: gives players the game mode has put in a TF2 class the class's player model in their team's colours,
/// animated from how they move and what they hold the way TF2's player animations are laid out (stand_, run_, crouch_
/// ... _MELEE). Players without a class keep their own body.
/// </summary>
public sealed class Tf2PlayerBodies : GameObjectSystem<Tf2PlayerBodies>
{
	sealed class Body
	{
		public Model Original;
		public string Class;
		public bool Blue;
		public readonly AnimationPlayer Animation = new() { UseBlendGrids = true };
		public readonly List<Component> Hidden = new();
		public float BodyYaw, BodyPitch;
		/// <summary>Weapon world models moved onto the class model, and where they were.</summary>
		public readonly Dictionary<GameObject, GameObject> Merged = new();
		public Model ClipModel;
		public string ClipSet;
		public readonly List<(string Name, bool Loop)> Clips = new();
	}

	readonly Dictionary<PlayerController, Body> _bodies = new();
	static readonly string[] Stances = ["stand", "run", "crouch", "crouch_walk", "airwalk", "swim"];
	static readonly string[] Sets = ["MELEE", "PDA", "PRIMARY", "SECONDARY", "BUILDING"];

	public Tf2PlayerBodies( Scene scene ) : base( scene )
	{
		Listen( Stage.FinishUpdate, 10, Update, "Tf2PlayerBodies" );
	}

	void Update()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer ) return;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			var info = Tf2ClassNames.Find( Tf2Teams.ClassOf( player ) );
			_bodies.TryGetValue( player, out var body );
			if ( info is null )
			{
				if ( body is not null ) Restore( player, body );
				continue;
			}
			if ( body is null ) _bodies[player] = body = new Body();
			Apply( player, body, info );
		}
		if ( !_bodies.Keys.Any( x => !x.IsValid() ) ) return;
		foreach ( var gone in _bodies.Keys.Where( x => !x.IsValid() ).ToList() )
		{
			_bodies[gone].Animation.Dispose();
			_bodies.Remove( gone );
		}
	}

	static void Apply( PlayerController player, Body body, Tf2ClassNames.Info info )
	{
		var renderer = player.Renderer;
		if ( !renderer.IsValid() ) return;
		var blue = Tf2Teams.IsBlue( player );
		// Others see a disguised Spy as the class and team he picked. He still sees himself as a Spy.
		var shown = info.Id;
		if ( player.IsProxy && Tf2Teams.Of( player ) is { DisguiseClass.Length: > 0 } disguise )
		{
			shown = disguise.DisguiseClass;
			blue = disguise.DisguiseBlue;
		}

		if ( body.Class != shown )
		{
			var model = Model.Load( $"mount://tf2/models/player/{shown}.mdl.vmdl" );
			if ( !model.IsValid() || model.IsError ) return;
			if ( body.Class is null )
			{
				body.Original = renderer.Model;
				// The citizen's clothes are bone-merged onto its skeleton and the dresser puts them back, so both go.
				foreach ( var component in renderer.GameObject.Components.GetAll<Component>( FindMode.EverythingInSelfAndDescendants ) )
				{
					if ( component == renderer || !component.Enabled ) continue;
					if ( component.GetType().Name == "Dresser" || component is SkinnedModelRenderer && component.GameObject.Name.StartsWith( "Clothing" ) )
					{
						component.Enabled = false;
						body.Hidden.Add( component );
					}
				}
			}
			body.Class = shown;
			body.Animation.Dispose();
			renderer.Model = model;
			body.Blue = !blue;
		}
		// TF2 class models carry their Über skins two after the team's.
		var skin = $"Skin {(blue ? 1 : 0) + (Tf2Status.Has( player.GameObject, Tf2Cond.Ubercharged ) ? 2 : 0)}";
		body.Blue = blue;
		if ( renderer.MaterialGroup != skin ) renderer.MaterialGroup = skin;

		HoldWeapon( player, body, renderer );
		Animate( player, body, renderer );
		Fade( player, renderer );
	}

	/// <summary>
	/// A cloaking Spy fades out. Others lose sight of him entirely; he sees his own viewmodel go faint, as TF2's cloak
	/// effect does.
	/// </summary>
	static void Fade( PlayerController player, SkinnedModelRenderer renderer )
	{
		var invisibility = Tf2Teams.Of( player )?.Invisibility ?? 0;
		var alpha = 1 - invisibility;
		var tint = Tf2Status.TintOf( player.GameObject ).WithAlpha( alpha );
		if ( renderer.Tint != tint ) renderer.Tint = tint;
		renderer.RenderType = alpha < 0.99f ? ModelRenderer.ShadowRenderType.Off : ModelRenderer.ShadowRenderType.On;
		foreach ( var child in renderer.GameObject.GetComponentsInChildren<ModelRenderer>() )
			if ( child != renderer && child.Tint != tint ) child.Tint = tint;
		if ( player.IsProxy ) return;
		var view = player.GameObject.GetComponent<BaseInventoryComponent>()?.ActiveItem is BaseCombatWeapon { WeaponModel: { } model } ? model : null;
		if ( view is null ) return;
		var viewTint = Color.White.WithAlpha( MathF.Max( 0.25f, alpha ) );
		foreach ( var part in view.GameObject.GetComponentsInChildren<ModelRenderer>() )
			if ( part.Tint != viewTint ) part.Tint = viewTint;
	}

	/// <summary>
	/// TF2's c_models share the player skeleton's weapon_bone, so the held one is bone-merged onto the class model the
	/// way TF2 attaches it, as NpcAnimator does for NPCs. Other games' weapons keep the hand the citizen gave them.
	/// </summary>
	static void HoldWeapon( PlayerController player, Body body, SkinnedModelRenderer renderer )
	{
		if ( player.GameObject.GetComponent<BaseInventoryComponent>()?.ActiveItem is not BaseCombatWeapon { WorldModel: { IsValid: true } world } ) return;
		var weaponRenderer = world.GetComponentInChildren<SkinnedModelRenderer>();
		if ( !weaponRenderer.IsValid() || weaponRenderer.BoneMergeTarget == renderer || weaponRenderer.Model?.Bones.HasBone( "weapon_bone" ) != true ) return;
		body.Merged.TryAdd( world, world.Parent );
		world.Parent = renderer.GameObject;
		world.LocalTransform = global::Transform.Zero;
		weaponRenderer.BoneMergeTarget = renderer;
	}

	static void Animate( PlayerController player, Body body, SkinnedModelRenderer renderer )
	{
		var sequences = ModelSequences.Of( renderer.Model );
		var set = WeaponSet( player, sequences );
		if ( body.ClipModel != renderer.Model || body.ClipSet != set )
		{
			body.ClipModel = renderer.Model;
			body.ClipSet = set;
			body.Clips.Clear();
			foreach ( var s in Stances )
			{
				var name = $"{s}_{set}";
				if ( sequences.Get( name ) is not null ) body.Clips.Add( (name, true) );
			}
		}
		if ( !body.Animation.Ensure( renderer, body.Clips, body.Clips.FirstOrDefault().Name ) ) return;

		var velocity = renderer.WorldRotation.Inverse * player.Velocity.WithZ( 0 );
		var speed = velocity.Length;
		var moving = speed > 10;
		var grounded = player.IsOnGround;
		var crouched = player.IsDucking;
		var swimming = player.Mode?.GetType().Name.Contains( "Swim", StringComparison.Ordinal ) == true;
		var stance = swimming ? "swim" : !grounded ? "airwalk" : crouched ? moving ? "crouch_walk" : "crouch" : moving ? "run" : "stand";
		var clip = $"{stance}_{set}";
		if ( sequences.Get( clip ) is not { } sequence ) clip = $"stand_{set}";

		var rate = 1f;
		if ( moving && stance is "run" or "crouch_walk" or "swim" )
		{
			// The 3x3 grid's middle stands still and its edge holds the eight strides, as Portal 2's robots use it.
			var edge = MathF.Max( MathF.Abs( velocity.x ), MathF.Abs( velocity.y ) );
			float x = velocity.x / edge, y = -velocity.y / edge;
			body.Animation.SetPoseParameter( "move_x", x );
			body.Animation.SetPoseParameter( "move_y", y );
			var strides = sequences.Get( clip )?.BlendGridSpeeds;
			if ( strides is { Length: 9 } )
			{
				float row = 1 - x, col = 1 + y;
				int r = Math.Min( (int)row, 1 ), c = Math.Min( (int)col, 1 );
				var a = MathX.Lerp( strides[r * 3 + c], strides[r * 3 + c + 1], col - c );
				var b = MathX.Lerp( strides[r * 3 + c + 3], strides[r * 3 + c + 4], col - c );
				var ground = MathX.Lerp( a, b, row - r );
				if ( ground > 1 ) rate = Math.Clamp( speed / ground, 0.3f, 2.5f );
			}
		}

		// Aim: the body leans and twists towards where the player looks.
		var eyes = player.EyeAngles;
		var yaw = Angles.NormalizeAngle( eyes.yaw - renderer.WorldRotation.Yaw() );
		var blend = Math.Clamp( Time.Delta * 10, 0, 1 );
		body.BodyYaw = MathX.Lerp( body.BodyYaw, Math.Clamp( yaw, -45, 45 ), blend );
		body.BodyPitch = MathX.Lerp( body.BodyPitch, Math.Clamp( -eyes.pitch, -45, 90 ), blend );
		body.Animation.SetPoseParameter( "body_yaw", body.BodyYaw );
		body.Animation.SetPoseParameter( "body_pitch", body.BodyPitch );
		body.Animation.Play( clip, rate, blend: true );
		body.Animation.Tick();
	}

	/// <summary>Which of the model's animation sets fits what the player holds: MELEE for the wrench, PDA for the PDAs, and so on.</summary>
	static string WeaponSet( PlayerController player, ModelSequences sequences )
	{
		var held = player.GameObject.GetComponent<BaseInventoryComponent>()?.ActiveItem;
		var set = held switch
		{
			null => "MELEE",
			ITf2HeldWeapon weapon => weapon.AnimationSet,
			Minigun => "PRIMARY",
			BaseCombatWeapon { HoldType: "pistol" } => "SECONDARY",
			BaseCombatWeapon { HoldType: "rifle" or "shotgun" or "rpg" } => "PRIMARY",
			BaseCombatWeapon => "PRIMARY",
			_ => "MELEE"
		};
		// Not every class has every set (the Heavy has no PDA), so fall back to one it has.
		return sequences.Get( $"stand_{set}" ) is not null ? set : Sets.FirstOrDefault( x => sequences.Get( $"stand_{x}" ) is not null ) ?? set;
	}

	void Restore( PlayerController player, Body body )
	{
		_bodies.Remove( player );
		body.Animation.Dispose();
		if ( !player.IsValid() ) return;
		if ( player.Renderer.IsValid() && body.Original.IsValid() )
		{
			player.Renderer.Model = body.Original;
			player.Renderer.MaterialGroup = null;
		}
		foreach ( var component in body.Hidden ) if ( component.IsValid() ) component.Enabled = true;
		foreach ( var (world, parent) in body.Merged )
		{
			if ( !world.IsValid() ) continue;
			if ( world.GetComponentInChildren<SkinnedModelRenderer>() is { } weaponRenderer ) weaponRenderer.BoneMergeTarget = null;
			if ( parent.IsValid() ) world.Parent = parent;
			world.LocalTransform = global::Transform.Zero;
		}
	}
}
