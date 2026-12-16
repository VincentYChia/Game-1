using System;
using Game1.Core.Combat;
using Game1.Core.Looks;
using Game1.Core.Progression;
using Godot;

namespace Game1.Godot;

/// <summary>
/// Camera-relative WASD movement on a CharacterBody3D (ADR-6: the new input
/// mapping of the existing 8-direction movement; simulation stays planar).
/// Uses physical key polling — no InputMap configuration required.
/// </summary>
public partial class PlayerController : CharacterBody3D
{
    [Export] public float MoveSpeed { get; set; } = 6.0f;
    [Export] public float SprintMultiplier { get; set; } = 1.6f;

    /// <summary>P11: jump velocity (~2.2-tile apex under gravity 24).</summary>
    [Export] public float JumpVelocity { get; set; } = 10.0f;

    /// <summary>Dev fly (F7 or double-tap Space): noclip free-flight to survey the
    /// megastructures. WASD flies along the look direction, Space/Ctrl = up/down,
    /// Shift = much faster; no gravity, no collision.</summary>
    [Export] public float FlySpeed { get; set; } = 28f;
    private bool _flying;
    private bool _spaceWasDown;
    private float _doubleTapTimer;   // >0 → inside the double-tap-Space window
    public bool Flying => _flying;
    public void ToggleFly() { _flying = !_flying; Velocity = Vector3.Zero; }

    /// <summary>P11 fall damage: called with the fall distance in tiles when
    /// landing from higher than the safe threshold.</summary>
    public Action<float>? OnHardLanding;
    public const float SafeFallTiles = 9.0f;   // 3x more forgiving before any damage

    private bool _wasAirborne;
    private float _peakY;
    private bool _suppressLanding;

    // CR3: the player's own PersonBody (PEOPLE_AND_GEAR_BUILD_SPEC 5.8), owned and ticked right here, the
    // way CombatWorld.Bodies.cs owns and ticks every enemy's CreatureBody. Built lazily on the first tick
    // the certified PlayerCharacter is known (D30: nothing shows until a real look can be assembled from the
    // player's actual equipment, never a guessed one), and fed a real PoseInput every physics frame from this
    // node's own locomotion (GlobalPosition, exactly as BodyInputs feeds an enemy's RootWorld) and the real
    // attack-phase state CombatWorld hands over through <see cref="SetAttackState"/> (the one place this file
    // reads sim truth; it never writes it, the same rule CombatWorld.Bodies.cs's body pass holds to).
    private PersonBody? _body;
    private PlayerCharacter? _character;
    private float _facingDeg;

    /// <summary>The body a renderer or a self-test reads to prove the player is live-posed; null before the
    /// certified character is known or before the look has finished its first build (D30).</summary>
    public PersonBody? Body => _body;

    /// <summary>CombatWorld's one hand-off (the minimal hook CR3 allows itself): the certified PlayerCharacter,
    /// set once right after CombatWorld.Build creates it, so <see cref="TickBody"/> can read the player's real
    /// equipment through PlayerLook.For instead of drawing an unarmed placeholder forever.</summary>
    public void SetCharacter(PlayerCharacter pc) => _character = pc;

    /// <summary>CombatWorld's other hand-off: the player's real attack-state-machine phase and timings, copied
    /// in every physics tick (CombatWorld owns the machine; this is a read, never a write). Idle by default, so
    /// a scene with no CombatWorld (PeopleLab, a unit fixture) still poses the body at rest.</summary>
    public void SetAttackState(AttackPhase phase, double phaseTimerMs, double windupMs, double activeMs,
                                double recoveryMs, double windup01)
    {
        _attackPhase = phase;
        _attackPhaseTimerMs = phaseTimerMs;
        _attackWindupMs = windupMs;
        _attackActiveMs = activeMs;
        _attackRecoveryMs = recoveryMs;
        _attackWindup01 = windup01;
    }

    private AttackPhase _attackPhase = AttackPhase.Idle;
    private double _attackPhaseTimerMs, _attackWindupMs, _attackActiveMs, _attackRecoveryMs, _attackWindup01;

    /// <summary>Teleport safely: reposition, kill momentum, and suppress the
    /// next landing's fall damage. The F5/F6 landscape tour drops the player in
    /// from height so they always land ON the surface, never inside it.</summary>
    public void TeleportTo(Vector3 pos)
    {
        Position = pos;
        Velocity = Vector3.Zero;
        _wasAirborne = false;
        _suppressLanding = true;
    }

    public override void _PhysicsProcess(double delta)
    {
        // While any popup/menu is open, freeze movement + jump (Space would
        // otherwise both advance dialogue AND launch a jump). Gravity still
        // runs so the body settles rather than floats.
        var menuOpen = UiHub.ScreenOpen;
        var camera = GetViewport().GetCamera3D();

        // double-tap Space toggles fly (creative-style), on the ground or in the air.
        var spaceDown = !menuOpen && Input.IsPhysicalKeyPressed(Key.Space);
        if (spaceDown && !_spaceWasDown)
        {
            if (_doubleTapTimer > 0f) { ToggleFly(); _doubleTapTimer = 0f; }
            else _doubleTapTimer = 0.28f;
        }
        _spaceWasDown = spaceDown;
        if (_doubleTapTimer > 0f) _doubleTapTimer -= (float)delta;

        // --- DEV FLY: noclip free-flight (no gravity, passes through terrain) ---
        if (_flying)
        {
            var fdir = Vector3.Zero;
            if (!menuOpen && camera is not null)
            {
                var f = -camera.GlobalTransform.Basis.Z;   // full 3-D look direction
                var r = camera.GlobalTransform.Basis.X;
                if (Input.IsKeyPressed(Key.W)) fdir += f;
                if (Input.IsKeyPressed(Key.S)) fdir -= f;
                if (Input.IsKeyPressed(Key.D)) fdir += r;
                if (Input.IsKeyPressed(Key.A)) fdir -= r;
                if (spaceDown) fdir += Vector3.Up;
                if (Input.IsKeyPressed(Key.Ctrl)) fdir -= Vector3.Up;
            }
            if (fdir.LengthSquared() > 1e-4f) fdir = fdir.Normalized();
            var fspeed = FlySpeed * (Input.IsKeyPressed(Key.Shift) ? SprintMultiplier * 2f : 1f);
            Position += fdir * fspeed * (float)delta;
            Velocity = Vector3.Zero;
            _wasAirborne = false;       // exiting fly never triggers fall damage
            _suppressLanding = true;
            return;
        }

        var input = Vector2.Zero;
        if (!menuOpen)
        {
            if (Input.IsKeyPressed(Key.W)) input.Y -= 1;
            if (Input.IsKeyPressed(Key.S)) input.Y += 1;
            if (Input.IsKeyPressed(Key.A)) input.X -= 1;
            if (Input.IsKeyPressed(Key.D)) input.X += 1;
        }
        input = input.Normalized();

        // Camera-relative: forward = camera's flattened -Z
        Vector3 direction;
        if (camera is not null)
        {
            var forward = -camera.GlobalTransform.Basis.Z;
            forward.Y = 0;
            forward = forward.Normalized();
            var right = camera.GlobalTransform.Basis.X;
            right.Y = 0;
            right = right.Normalized();
            direction = (right * input.X + forward * -input.Y).Normalized();
        }
        else
        {
            direction = new Vector3(input.X, 0, input.Y);
        }

        var speed = MoveSpeed * (Input.IsKeyPressed(Key.Shift) ? SprintMultiplier : 1f);
        var velocity = Velocity;
        velocity.X = direction.X * speed;
        velocity.Z = direction.Z * speed;

        // P11: jump + gravity + fall tracking
        if (IsOnFloor())
        {
            if (_wasAirborne)
            {
                var drop = _peakY - Position.Y;
                if (!_suppressLanding && drop > SafeFallTiles)
                    OnHardLanding?.Invoke(drop - SafeFallTiles);
                _wasAirborne = false;
                _suppressLanding = false;
            }
            velocity.Y = !menuOpen && Input.IsPhysicalKeyPressed(Key.Space)
                ? JumpVelocity : 0;
        }
        else
        {
            if (!_wasAirborne)
            {
                _wasAirborne = true;
                _peakY = Position.Y;
            }
            _peakY = Math.Max(_peakY, Position.Y);
            velocity.Y -= 24f * (float)delta;
        }

        Velocity = velocity;
        MoveAndSlide();

        // Catastrophe net ONLY. The solid HeightMapShape3D collider now rests
        // the player on the terrain via physics (no per-frame Y override → no
        // vibration). This large threshold only rescues a gross fall-through far
        // below the surface, so it never fires during normal walking.
        var groundY = TerrainHeightField.HMesh(Position.X, Position.Z);
        if (Position.Y < groundY - 4f)
        {
            var p = Position;
            p.Y = groundY + 0.5f;
            Position = p;
            Velocity = Vector3.Zero;
        }

        TickBody(delta);
    }

    /// <summary>
    /// CR3: construct the body once (D30: lazily, the first tick a real PlayerCharacter is known and the
    /// people library can resolve a context — a scene with neither, such as a bare unit fixture, simply never
    /// grows one), then feed it exactly one PoseInput every physics tick, mirroring CombatWorld.Bodies.cs's
    /// BodyInputs: RootWorld is this node's own just-written position (fact 7.1's rule for an enemy, read here
    /// for the player), GroundOffset is HMesh(root) - root.Y (CreatureBody.GroundOffsetAt's formula, inlined:
    /// PersonBody carries no tile cache of its own), and the attack phase is whatever CombatWorld last handed
    /// <see cref="SetAttackState"/> this tick. The solver infers the walk/idle gait itself from how RootWorld
    /// moves between ticks (BodyPose.cs's _lastRoot), so simply handing it the real, moving position - as
    /// MoveAndSlide above just wrote it - is the whole of what makes the body walk when the player walks.
    /// </summary>
    private void TickBody(double delta)
    {
        if (_character is null) return;
        var ctx = PeopleLibrary.Context;
        if (ctx is null) return;   // the people library failed to load; BodyLibrary.Init already warned once
        if (_body is null)
        {
            var look = PlayerLook.For(_character.Equipment, default, ctx);
            var body = PersonBody.Create(look, PersonKind.Player, 0f);
            body.GroundAt = TerrainHeightField.HMesh;
            AddChild(body);
            _body = body;
        }

        var horiz = new Vector2(Velocity.X, Velocity.Z);
        if (horiz.LengthSquared() > 0.01f) _facingDeg = Mathf.RadToDeg(Mathf.Atan2(horiz.Y, horiz.X));

        var cam = GetViewport()?.GetCamera3D();
        Vector3? camPos = cam is not null ? cam.GlobalPosition : null;
        var root = GlobalPosition;
        var phase = _attackPhase switch
        {
            AttackPhase.Windup => BodyAttackPhase.Windup,
            AttackPhase.Active => BodyAttackPhase.Active,
            AttackPhase.Recovery => BodyAttackPhase.Recovery,
            _ => BodyAttackPhase.Idle,
        };
        var input = new PoseInput
        {
            Dt = (float)delta,
            Tick = unchecked((int)Engine.GetPhysicsFrames()),
            RootWorld = root,
            GroundOffset = (float)TerrainHeightField.HMesh(root.X, root.Z) - root.Y,
            CameraDistance = camPos is { } c ? c.DistanceTo(root) : float.PositiveInfinity,
            FacingDeg = _facingDeg,
            AttackAngleDeg = _facingDeg,
            Ai = BodyAiState.Idle,
            Phase = phase,
            Windup01 = (float)_attackWindup01,
            PhaseTimerMs = (float)_attackPhaseTimerMs,
            WindupMs = (float)_attackWindupMs,
            ActiveMs = (float)_attackActiveMs,
            RecoveryMs = (float)_attackRecoveryMs,
            StrikeU = float.NaN,
            Alive = true,
            SpeedNominal = MoveSpeed,
            HpFrac = 1f,
            StatusHue = Colors.White,
            People = new PeopleInput
            {
                BindSplayDeg = (float)ctx.Kit.BindSplayDeg,
                ArmSplayDeg = _body!.Look?.ArmSplayDeg ?? 0f,
                TravelWorld = new Vector3(Velocity.X, 0f, Velocity.Z),
            },
        };
        _body.Tick(input, new PersonFrame(camPos, FirstPersonCell.Show, 0f, 60));
    }
}
