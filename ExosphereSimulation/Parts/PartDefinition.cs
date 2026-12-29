namespace Exosphere.Simulation.Parts;

using System.Text.Json;
using System.Text.Json.Serialization;
using Exosphere.Simulation.Propulsion;

public enum PartCategory
{
    Command, Engine, FuelTank, Structure,
    Electrical, Landing, Decoupler, Fairing, RCS
}

/// <summary>
/// A small propellant tank embedded in a part at its own station (Starship's LOX header in
/// the nose, CH4 header in the tank section). It is loaded full, adds its mass at
/// <see cref="CenterYM"/> from the part centre, and feeds the engines only once the stage's
/// main tanks can no longer fund the demand (main tanks emptied or vented), as landing
/// burns draw on header propellant.
/// </summary>
/// <summary>A vent discharge point and outward exhaust direction, part-local.</summary>
public class VentOutletDef
{
    [JsonPropertyName("position")] public double[] PositionM { get; set; } = [0, 0, 0];
    [JsonPropertyName("exhaust_direction")] public double[] ExhaustDirectionValues { get; set; } = [0, 1, 0];
    [JsonPropertyName("diameter_m")] public double DiameterM { get; set; }
    [JsonIgnore] public Exosphere.Simulation.Math.Vector3d Position => new(PositionM[0], PositionM[1], PositionM[2]);
    [JsonIgnore] public Exosphere.Simulation.Math.Vector3d ExhaustDirection =>
        new Exosphere.Simulation.Math.Vector3d(ExhaustDirectionValues[0], ExhaustDirectionValues[1], ExhaustDirectionValues[2]).Normalized;
}

/// <summary>Exit plane of a model-less engine part, part-local.</summary>
public class NozzleExitDef
{
    [JsonPropertyName("y_m")] public double YM { get; set; }
    [JsonPropertyName("diameter_m")] public double DiameterM { get; set; }
}

/// <summary>Central radii of gyration of a part's dry structure (m).</summary>
public class DryGyrationDef
{
    /// <summary>About a transverse axis through the dry centre (pitch/yaw).</summary>
    [JsonPropertyName("transverse_m")] public double TransverseM { get; set; }
    /// <summary>About the part axis (roll).</summary>
    [JsonPropertyName("axial_m")] public double AxialM { get; set; }
}

/// <summary>
/// What a part contributes to keeping its crew alive: the cabin itself, or stores that feed it
/// (the Apollo service module's oxygen and fuel-cell water). Loads at launch, SI units.
/// </summary>
public class LifeSupportDef
{
    /// <summary>Free gas volume of the pressurized cabin; zero for a part that only holds stores.</summary>
    [JsonPropertyName("cabin_volume_m3")] public double CabinVolumeM3 { get; set; }
    [JsonPropertyName("oxygen_kg")] public double OxygenKg { get; set; }
    /// <summary>Drinking water; zero when no published load was found.</summary>
    [JsonPropertyName("water_kg")] public double WaterKg { get; set; }
    /// <summary>Drinkable water the fuel cells add while the part is attached.</summary>
    [JsonPropertyName("water_production_kg_per_day")] public double WaterProductionKgPerDay { get; set; }
    [JsonPropertyName("food_kg")] public double FoodKg { get; set; }
    /// <summary>CO2 the lithium hydroxide aboard can absorb.</summary>
    [JsonPropertyName("co2_sorbent_kg")] public double Co2SorbentKg { get; set; }
}

/// <summary>
/// A main-propellant tank along the part axis (+Y = forward). The settled liquid column
/// fills it from <see cref="BottomYM"/>; its cylinder of <see cref="RadiusM"/> stands in for
/// the real barrel and domes at equal volume.
/// </summary>
public class PropellantTankDef
{
    /// <summary>"liquid_fuel", "oxidizer", "monopropellant" or "solid".</summary>
    [JsonPropertyName("resource")] public string Resource { get; set; } = "";
    [JsonPropertyName("bottom_y_m")] public double BottomYM { get; set; }
    [JsonPropertyName("top_y_m")] public double TopYM { get; set; }
    [JsonPropertyName("radius_m")] public double RadiusM { get; set; }
    [JsonPropertyName("density_kg_m3")] public double DensityKgPerM3 { get; set; }
    /// <summary>Optional tank-specific first-mode equivalent viscous damping ratio; null is inviscid.</summary>
    [JsonPropertyName("slosh_damping_ratio")] public double? SloshDampingRatio { get; set; }

    [JsonIgnore]
    public PartMassComponentKind Kind => Resource.ToLowerInvariant() switch
    {
        "liquid_fuel" => PartMassComponentKind.LiquidFuel,
        "oxidizer" => PartMassComponentKind.Oxidizer,
        "monopropellant" => PartMassComponentKind.Monopropellant,
        "solid" => PartMassComponentKind.SolidFuel,
        _ => throw new InvalidDataException($"Unknown propellant tank resource '{Resource}'."),
    };

    /// <summary>Mass the declared tank holds when full (kg).</summary>
    [JsonIgnore]
    public double CapacityKg => DensityKgPerM3 * System.Math.PI * RadiusM * RadiusM * (TopYM - BottomYM);
}

public class HeaderTankDef
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    /// <summary>"oxidizer" or "liquid_fuel".</summary>
    [JsonPropertyName("propellant")] public string Propellant { get; set; } = "";
    [JsonPropertyName("capacity_kg")] public double CapacityKg { get; set; }
    [JsonPropertyName("center_y_m")] public double CenterYM { get; set; }

    public bool IsOxidizer => Propellant.Equals("oxidizer", StringComparison.OrdinalIgnoreCase);
    public bool IsLiquidFuel => Propellant.Equals("liquid_fuel", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// One hinged aerodynamic control surface on a part (Starship's body flaps). The hinge line
/// runs along the part axis at <see cref="HingeYM"/> from the part centre, on the hull side
/// <see cref="Side"/> (+1 = +Z, −1 = −Z). Deflection 0 folds the flap against the leeward
/// (+X) hull; 90° extends it straight out sideways, broadside to a belly-first (−X) flow.
/// </summary>
public class BodyFlapDef
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("hinge_y_m")] public double HingeYM { get; set; }
    [JsonPropertyName("side")] public int Side { get; set; } = 1;
    /// <summary>Radial position of the hinge line; zero uses the part radius.</summary>
    [JsonPropertyName("hinge_radius_m")] public double HingeRadiusM { get; set; }
    /// <summary>Extent along the hull axis (m).</summary>
    [JsonPropertyName("length_m")] public double LengthM { get; set; }
    /// <summary>Extent from the hinge to the tip (m).</summary>
    [JsonPropertyName("span_m")] public double SpanM { get; set; }
    [JsonPropertyName("min_deflection_deg")] public double MinDeflectionDeg { get; set; }
    [JsonPropertyName("max_deflection_deg")] public double MaxDeflectionDeg { get; set; } = 90.0;
    [JsonPropertyName("neutral_deflection_deg")] public double NeutralDeflectionDeg { get; set; } = 45.0;
    [JsonPropertyName("rate_deg_per_s")] public double RateDegPerS { get; set; } = 25.0;
    /// <summary>
    /// Lean (deg) of the hinge line toward the hull axis going forward: a flap hinged along
    /// a nose-cone generatrix rather than parallel to the axis. Its plate normal then has a
    /// component along the axis, so the pair's differential deflection turns the ship about
    /// the belly normal. Zero keeps the hinge parallel to the axis.
    /// </summary>
    [JsonPropertyName("hinge_tilt_deg")] public double HingeTiltDeg { get; set; }
}

/// <summary>
/// One reaction-control thruster: its nozzle position (part frame, metres from the part
/// centre), the direction of the force it puts on the vehicle, its vacuum thrust and Isp.
/// </summary>
public class RcsThrusterDef
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("position")] public double[] Position { get; set; } = [0, 0, 0];
    [JsonPropertyName("direction")] public double[] Direction { get; set; } = [0, 1, 0];
    [JsonPropertyName("thrust_n")] public double ThrustN { get; set; }
    [JsonPropertyName("isp_s")] public double IspS { get; set; }
}

/// <summary>
/// Ring of identical solid motors that push the part along the stack when it stages: retro-rockets on
/// the spent stage, ullage motors under the next one. Their propellant is part of the dry mass.
/// </summary>
public class SeparationMotorDef
{
    [JsonPropertyName("count")] public int Count { get; set; }
    [JsonPropertyName("thrust_n")] public double ThrustN { get; set; }
    [JsonPropertyName("burn_s")] public double BurnS { get; set; }
    /// <summary>Outward cant of the nozzles; the sideways parts of a full ring cancel.</summary>
    [JsonPropertyName("cant_deg")] public double CantDeg { get; set; }
    /// <summary>Force on the part: +1 toward the nose, -1 toward the tail.</summary>
    [JsonPropertyName("direction_y")] public double DirectionY { get; set; } = 1.0;
    /// <summary>Nozzle ring, metres from the part centre.</summary>
    [JsonPropertyName("position_y_m")] public double PositionYM { get; set; }
    [JsonPropertyName("radius_m")] public double RadiusM { get; set; }

    [JsonIgnore] public double AxialForceN => Count * ThrustN
        * System.Math.Cos(CantDeg * System.Math.PI / 180.0) * System.Math.Sign(DirectionY);
}

public class AttachmentNodeDef
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";
    [JsonPropertyName("position")]
    public double[] Position { get; set; } = [0, 0, 0];
    [JsonPropertyName("size")]
    public int Size { get; set; } = 1;
    [JsonPropertyName("type")]
    public string Type { get; set; } = "stack";  // stack | radial | fairing | engine_bell
}

public class PartDefinition
{
    [JsonPropertyName("id")]          public string Id          { get; set; } = "";
    [JsonPropertyName("name")]        public string Name        { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("category")]    public string CategoryStr { get; set; } = "structure";
    [JsonPropertyName("vehicle_family")] public string VehicleFamily { get; set; } = "";
    [JsonPropertyName("vehicle_role")] public string VehicleRole { get; set; } = "";
    /// <summary>What the crew and the ground call it: the stage, on its engines, or the item that is dropped.</summary>
    [JsonPropertyName("callout_name")] public string CalloutName { get; set; } = "";
    /// <summary>Guidance electronics included in this aggregate part's dry mass.</summary>
    [JsonPropertyName("integrated_avionics")] public bool IntegratedAvionics { get; set; }
    /// <summary>Payload enclosed by its carrier; exposed when it becomes a graph root.</summary>
    [JsonPropertyName("internal_payload")] public bool InternalPayload { get; set; }
    [JsonPropertyName("mass_dry")]    public double MassDry     { get; set; }
    [JsonPropertyName("cost")]        public double Cost        { get; set; }
    [JsonPropertyName("drag_coefficient")] public double DragCoefficient { get; set; } = 0.2;
    // Optional vehicle-specific axial Cd. Zero preserves the legacy 0.6 cylinder model.
    [JsonPropertyName("axial_drag_coefficient")]
    public double AxialDragCoefficient { get; set; }
    /// <summary>
    /// Signed aerodynamic centre offset from the vessel centre of mass along local +Y.
    /// Null preserves the generic launch-vehicle estimate; capsules use a positive offset
    /// so their blunt heat-shield end (-Y) is statically stable into the flow.
    /// </summary>
    [JsonPropertyName("aerodynamic_center_offset_y_m")]
    public double? AerodynamicCenterOffsetYM { get; set; }
    /// <summary>
    /// Hypersonic trim angle of attack (degrees) of a blunt capsule whose centre of mass is
    /// offset from its axis (Apollo CM: ~17° for L/D ≈ 0.3). Applies while the capsule flies
    /// alone: its aerodynamic force then runs along the axis and the trim tilt makes lift.
    /// </summary>
    [JsonPropertyName("capsule_trim_angle_of_attack_deg")]
    public double? CapsuleTrimAngleOfAttackDeg { get; set; }
    /// <summary>Hypersonic axial-force coefficient of that capsule (Apollo CM ≈ 1.3).</summary>
    [JsonPropertyName("capsule_axial_force_coefficient")]
    public double CapsuleAxialForceCoefficient { get; set; }
    /// <summary>Static margin for the standalone root configuration, not the attached launch stack.</summary>
    [JsonPropertyName("standalone_aerodynamic_center_offset_y_m")]
    public double? StandaloneAerodynamicCenterOffsetYM { get; set; }
    /// <summary>
    /// Centre of the dry structure along the part axis, from the part centre (m). Zero is a
    /// uniform structure; a nose section is a shell whose area concentrates near its base.
    /// </summary>
    [JsonPropertyName("dry_mass_center_y_m")]
    public double DryMassCenterYM { get; set; }
    /// <summary>
    /// Central radii of gyration of the dry structure about its own centre (m). Null keeps the
    /// uniform part cylinder. Fidelity data: requires a <c>dryGyration</c> provenance record.
    /// </summary>
    [JsonPropertyName("dry_gyration_m")]
    public DryGyrationDef? DryGyration { get; set; }
    /// <summary>
    /// Main-propellant tanks along the part axis: each resource settles as a liquid column on
    /// its tank's aft end. A resource without a tank fills the part cylinder uniformly.
    /// Fidelity data: requires a <c>propellantTanks</c> provenance record.
    /// </summary>
    [JsonPropertyName("propellant_tanks")]
    public List<PropellantTankDef> PropellantTanks { get; set; } = [];
    /// <summary>
    /// Where this part's main-tank vent discharges (part-local), for variable-mass transport.
    /// Fidelity data: requires a <c>ventOutlet</c> provenance record.
    /// </summary>
    [JsonPropertyName("vent_outlet")]
    public VentOutletDef? VentOutlet { get; set; }
    /// <summary>
    /// Nozzle exit of an engine part without an engine model (part-local, at zero gimbal).
    /// Engines with a model use the model's declared exit relative to each mount.
    /// </summary>
    [JsonPropertyName("nozzle_exit")]
    public NozzleExitDef? NozzleExit { get; set; }
    /// <summary>Embedded header tanks (see <see cref="HeaderTankDef"/>).</summary>
    [JsonPropertyName("header_tanks")]
    public List<HeaderTankDef> HeaderTanks { get; set; } = [];

    /// <summary>The declared tank of a main resource, or null.</summary>
    public PropellantTankDef? FindPropellantTank(PartMassComponentKind kind)
    {
        foreach (var tank in PropellantTanks)
            if (tank.Kind == kind) return tank;
        return null;
    }

    /// <summary>Hinged control surfaces carried by this part (see <see cref="BodyFlapDef"/>).</summary>
    [JsonPropertyName("body_flaps")]
    public List<BodyFlapDef> BodyFlaps { get; set; } = [];
    /// <summary>Reaction-control thrusters (see <see cref="RcsThrusterDef"/>).</summary>
    [JsonPropertyName("rcs_thrusters")]
    public List<RcsThrusterDef> RcsThrusters { get; set; } = [];
    [JsonPropertyName("separation_motors")] public SeparationMotorDef? SeparationMotors { get; set; }
    /// <summary>Seconds after its stage clock starts when the part is cut loose; 0 keeps it.</summary>
    [JsonPropertyName("falls_off_after_s")] public double FallsOffAfterS { get; set; }
    [JsonPropertyName("heat_tolerance")]   public double HeatTolerance   { get; set; } = 1200;
    [JsonPropertyName("has_heat_shield")]  public bool   HasHeatShield   { get; set; }
    /// <summary>
    /// Outward normal of the protected windward face in vessel-local coordinates.
    /// The legacy/default value preserves Starship's ventral -X tile orientation;
    /// capsules can declare an axial shield without vehicle-family branches.
    /// </summary>
    [JsonPropertyName("heat_shield_normal")]
    public double[] HeatShieldNormal { get; set; } = [-1.0, 0.0, 0.0];
    [JsonPropertyName("attachment_nodes")] public List<AttachmentNodeDef> AttachmentNodes { get; set; } = new();

    // Thermal protection. The defaults describe Starship's ventral tiles over a stainless
    // hull; a part only uses them when has_heat_shield is set.

    /// <summary>
    /// Heat capacity of the TPS layer per unit area (J/(m²·K)). Starship's silica tiles are
    /// ~7 kg/m² at ~1000 J/(kg·K). Low on purpose: a heat shield works by getting hot fast
    /// and radiating, not by soaking heat up.
    /// </summary>
    [JsonPropertyName("tps_heat_capacity_per_area")]
    public double TpsHeatCapacityPerArea { get; set; } = 7_000.0;

    /// <summary>
    /// Thermal conductance from the TPS face through to the structure (W/(m²·K)). This is
    /// the number that decides whether the vehicle survives: ~0.1 W/(m·K) of silica over
    /// 2 cm gives ~5, which passes only a few kW/m² inward out of hundreds.
    /// </summary>
    [JsonPropertyName("tps_conductance")]
    public double TpsConductance { get; set; } = 5.0;

    /// <summary>
    /// Heat capacity of the load-bearing skin per unit area (J/(m²·K)). ~4 mm of stainless
    /// at 7900 kg/m³ and 500 J/(kg·K). Only the shell participates on entry timescales —
    /// the propellant and structure deeper in do not have time to warm up.
    /// </summary>
    [JsonPropertyName("structure_heat_capacity_per_area")]
    public double StructureHeatCapacityPerArea { get; set; } = 15_800.0;

    // Physical envelope. These values let the aerodynamic model use the actual vehicle
    // dimensions instead of inferring a fictional length from the number of logical parts.
    [JsonPropertyName("length_m")]   public double LengthM   { get; set; }
    [JsonPropertyName("diameter_m")] public double DiameterM { get; set; }

    /// <summary>
    /// Radius of curvature (m) of the part's forward stagnation region, for the
    /// Sutton-Graves stagnation-point correlation. 0 (default) means "not a nose":
    /// the aggregate falls back to the hull radius.
    /// </summary>
    [JsonPropertyName("nose_radius_m")]
    public double NoseRadiusM { get; set; }

    /// <summary>
    /// Length (m) of the tangent-ogive nose at the top of this part, included in
    /// <see cref="LengthM"/>. Zero means a cylinder (a blunt top face if it leads the stack).
    /// Sets where the slender-body nose lift acts and the nose's crossflow planform.
    /// </summary>
    [JsonPropertyName("nose_length_m")]
    public double NoseLengthM { get; set; }

    /// <summary>
    /// Declares this part as carrying a pair of tower catch-pin hardpoints (real-world
    /// example: Starship V3's planned ship-catch fittings near the nose flare). Zero (the
    /// default) means "no catch pins" — the same "0 = not applicable" convention already
    /// used by <see cref="NoseRadiusM"/>, so most parts need no new field at all.
    /// </summary>
    [JsonPropertyName("catch_pin_lateral_offset_m")]
    public double CatchPinLateralOffsetM { get; set; }
    /// <summary>Offset along local +Y from this part's own datum to the pin pair (m).</summary>
    [JsonPropertyName("catch_pin_offset_y_m")]
    public double CatchPinOffsetYM { get; set; }
    /// <summary>Physical radius of one catch pin, for the contact-penetration test (m).</summary>
    [JsonPropertyName("catch_pin_radius_m")]
    public double CatchPinRadiusM { get; set; } = 0.4;

    /// <summary>Effective spring stiffness of one pin and its cradle support (N/m).</summary>
    [JsonPropertyName("catch_pin_spring_stiffness_n_m")]
    public double CatchPinSpringStiffnessNPerM { get; set; } = 1.2e6;

    // Engine
    [JsonPropertyName("thrust_vac")]   public double ThrustVac   { get; set; }
    [JsonPropertyName("thrust_sl")]    public double ThrustSL    { get; set; }
    [JsonPropertyName("isp_vac")]      public double IspVac      { get; set; }
    [JsonPropertyName("isp_sl")]       public double IspSL       { get; set; }
    [JsonPropertyName("gimbal_range")] public double GimbalRange { get; set; }
    [JsonPropertyName("fuel_type")]    public string FuelTypeStr { get; set; } = "";
    [JsonPropertyName("is_rcs")]       public bool IsRCS         { get; set; }
    [JsonPropertyName("engine_count")] public int EngineCount    { get; set; } = 1;
    [JsonPropertyName("engine_model_id")] public string EngineModelId { get; set; } = "";
    [JsonPropertyName("engine_cluster_id")] public string EngineClusterId { get; set; } = "";
    [JsonPropertyName("engine_chill_seconds")] public double EngineChillSeconds { get; set; } = 0.15;
    [JsonPropertyName("engine_spin_prime_seconds")] public double EngineSpinPrimeSeconds { get; set; } = 0.15;
    [JsonPropertyName("engine_ignition_seconds")] public double EngineIgnitionSeconds { get; set; } = 0.10;
    [JsonPropertyName("engine_purge_seconds")] public double EnginePurgeSeconds { get; set; } = 0.20;
    [JsonPropertyName("engine_startup_seconds")] public double EngineStartupSeconds { get; set; } = 0.50;
    [JsonPropertyName("engine_shutdown_seconds")] public double EngineShutdownSeconds { get; set; } = 0.20;
    [JsonPropertyName("mixture_ratio")] public double MixtureRatio { get; set; }
    [JsonIgnore] public EngineModelDefinition? ResolvedEngineModel { get; set; }
    [JsonIgnore] public IReadOnlyDictionary<string, EngineModelDefinition>
        ResolvedEngineModels { get; set; } =
            new Dictionary<string, EngineModelDefinition>(StringComparer.Ordinal);
    [JsonIgnore] public EngineClusterDefinition? ResolvedEngineCluster { get; set; }
    // Axial location of the effective thrust plane relative to this part's centre.
    [JsonPropertyName("thrust_position_y_m")] public double ThrustPositionYM { get; set; }

    // Deepest stable throttle the engine can sustain, as a fraction of rated thrust.
    // Real Raptor 2 deep-throttles to ~40 % (full-flow staged combustion stays lit but the
    // turbopumps cannot run arbitrarily slow). This is informational: it is ENFORCED only when
    // the caller opts in (see Part.ApplyThrottleFloor), so ascent and EDL can combine the
    // physical floor with discrete engine selection.
    // 0 means "no documented floor" (e.g. throwaway test engines), and the engine may idle to 0.
    [JsonPropertyName("min_throttle")] public double MinThrottle { get; set; }

    // Tank
    [JsonPropertyName("fuel_capacity_lf")]    public double FuelCapacityLF    { get; set; }
    [JsonPropertyName("fuel_capacity_ox")]    public double FuelCapacityOx    { get; set; }
    [JsonPropertyName("fuel_capacity_solid")] public double FuelCapacitySolid { get; set; }
    [JsonPropertyName("fuel_capacity_mono")]  public double FuelCapacityMono  { get; set; }
    /// <summary>
    /// Whether this part's declared RCS thrusters are live at launch. Gemini's re-entry RCS rings stayed
    /// off until the crew armed them, which is how Gemini 8 regained control.
    /// </summary>
    [JsonPropertyName("rcs_attitude_starts_enabled")] public bool RcsAttitudeStartsEnabled { get; set; } = true;
    /// <summary>
    /// A standby RCS that is armed when its vehicle no longer carries any other part with
    /// thrusters (the Apollo CM system, pressurised just before CM/SM separation).
    /// </summary>
    [JsonPropertyName("rcs_arms_when_isolated")] public bool RcsArmsWhenIsolated { get; set; }
    /// <summary>
    /// An RCS switched on when its part's stage becomes the current one, i.e. when the stage
    /// below separates (S-IVB APS, Gemini OAMS, Starship cold-gas thrusters).
    /// </summary>
    [JsonPropertyName("rcs_arms_with_stage")] public bool RcsArmsWithStage { get; set; }
    [JsonPropertyName("ec_capacity")]         public double ECCapacity        { get; set; }

    // Crew / landing / parachute
    [JsonPropertyName("max_crew")]       public int    MaxCrew       { get; set; }
    /// <summary>
    /// Cabin and consumables (see <see cref="LifeSupportDef"/>). Fidelity data: requires a
    /// <c>lifeSupport</c> provenance record. A cabin without it is not modelled and flies uncrewed.
    /// </summary>
    [JsonPropertyName("life_support")]   public LifeSupportDef? LifeSupport { get; set; }
    [JsonPropertyName("max_load")]       public double MaxLoad       { get; set; }
    [JsonPropertyName("deployable")]     public bool   Deployable    { get; set; }
    // Landing-contact properties use SI units. Aggregate gear parts may represent a ring of
    // several identical feet; the reference offset follows the current render/skirt datum,
    // while the CoM offset is the physical moment arm used for torque.
    [JsonPropertyName("spring_strength")]       public double SpringStrength       { get; set; }
    [JsonPropertyName("damper_strength")]       public double DamperStrength       { get; set; }
    [JsonPropertyName("suspension_travel_m")]   public double SuspensionTravelM    { get; set; }
    [JsonPropertyName("contact_radius_m")]      public double ContactRadiusM       { get; set; }
    [JsonPropertyName("static_friction")]       public double StaticFriction       { get; set; }
    [JsonPropertyName("dynamic_friction")]      public double DynamicFriction      { get; set; }
    [JsonPropertyName("contact_point_count")]   public int    ContactPointCount    { get; set; }
    [JsonPropertyName("contact_ring_radius_m")] public double ContactRingRadiusM   { get; set; }
    [JsonPropertyName("contact_offset_y_m")]    public double ContactOffsetYM      { get; set; }
    [JsonPropertyName("contact_com_offset_y_m")]public double ContactComOffsetYM   { get; set; }
    [JsonPropertyName("drag_chute")]     public double DragChute     { get; set; }
    [JsonPropertyName("deploy_altitude")]public double DeployAltitude{ get; set; }
    [JsonPropertyName("semi_deploy_altitude")]
    public double SemiDeployAltitude { get; set; }
    [JsonPropertyName("semi_deploy_drag")]
    public double SemiDeployDrag { get; set; }
    /// <summary>
    /// Minimum ambient pressure for parachute deployment, as a FRACTION of 101 325 Pa
    /// (dimensionless, [0, 1]), not pascals. A pascal value such as 1800 can never be met.
    /// </summary>
    [JsonPropertyName("min_pressure_deploy")]
    public double MinPressureDeploy { get; set; }
    [JsonPropertyName("splashdown_capable")]
    public bool SplashdownCapable { get; set; }
    [JsonPropertyName("max_splashdown_speed_mps")]
    public double MaxSplashdownSpeedMps { get; set; }
    /// <summary>
    /// When staged, detach the decoupler itself with the subtree below it. This models
    /// clamp rings that remain on the launch vehicle instead of the spacecraft.
    /// </summary>
    [JsonPropertyName("detach_with_lower_stage")]
    public bool DetachWithLowerStage { get; set; }
    /// <summary>
    /// Explicit mechanical-stage order. Higher values fire first; equal/default
    /// values preserve stack order for legacy crafts.
    /// </summary>
    [JsonPropertyName("stage_priority")]
    public int StagePriority { get; set; }

    /// <summary>
    /// Total separation impulse (N·s) the decoupler's pushers/springs deliver along the
    /// stack axis. Applied equal-and-opposite, so the relative opening rate is J/μ with
    /// μ the reduced mass. 0 (default) falls back to Vessel.DefaultSeparationOpeningMs.
    /// </summary>
    [JsonPropertyName("separation_impulse_ns")]
    public double SeparationImpulseNs { get; set; }

    // Docking. A docking part names an attachment node whose local position is
    // resolved through the same graph geometry used by VAB and centre-of-mass.
    [JsonPropertyName("is_docking_port")]
    public bool IsDockingPort { get; set; }
    [JsonPropertyName("docking_node_id")]
    public string DockingNodeId { get; set; } = "dock";
    [JsonPropertyName("docking_axis_local")]
    public double[] DockingAxisLocal { get; set; } = [0.0, 1.0, 0.0];
    [JsonPropertyName("docking_capture_range_m")]
    public double DockingCaptureRangeM { get; set; } = 0.5;
    [JsonPropertyName("docking_max_capture_speed_mps")]
    public double DockingMaxCaptureSpeedMps { get; set; } = 0.3;
    [JsonPropertyName("docking_alignment_tolerance_deg")]
    public double DockingAlignmentToleranceDeg { get; set; } = 15.0;

    [JsonIgnore]
    public PartCategory Category => CategoryStr.ToLowerInvariant() switch
    {
        "command"     => PartCategory.Command,
        "engine"      => PartCategory.Engine,
        "fuel_tank"   => PartCategory.FuelTank,
        "structure"   => PartCategory.Structure,
        "electrical"  => PartCategory.Electrical,
        "landing"     => PartCategory.Landing,
        "decoupler"   => PartCategory.Decoupler,
        "fairing"     => PartCategory.Fairing,
        "rcs"         => PartCategory.RCS,
        _             => PartCategory.Structure
    };

    [JsonIgnore]
    public bool IsStarshipFamily =>
        string.Equals(VehicleFamily, "starship", StringComparison.OrdinalIgnoreCase);

    public bool HasVehicleRole(string role) =>
        string.Equals(VehicleRole, role, StringComparison.OrdinalIgnoreCase);

    /// <summary>Ending of the id of one of the two halves a fairing splits into.</summary>
    public const string FairingHalfSuffix = "_half";

    /// <summary>
    /// One of the two equal halves of this fairing: half the mass over the same length, with
    /// nothing left to attach or deploy. Its centre of mass stays on the vehicle axis, where the
    /// closed fairing had it.
    /// </summary>
    public PartDefinition CreateFairingHalf()
    {
        var half = (PartDefinition)MemberwiseClone();
        half.Id = Id + FairingHalfSuffix;
        half.Name = Name + " (half)";
        half.MassDry = MassDry * 0.5;
        half.Cost = Cost * 0.5;
        half.Deployable = false;
        half.AttachmentNodes = [];
        return half;
    }

    private static readonly JsonSerializerOptions _opts = new()
    {
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip
    };

    public static PartDefinition LoadFromJson(string jsonPath)
    {
        var text = File.ReadAllText(jsonPath);
        var definition = JsonSerializer.Deserialize<PartDefinition>(text, _opts)
            ?? throw new InvalidOperationException(
                $"Failed to parse part JSON: {jsonPath}");
        definition.ValidateDockingDefinition(jsonPath);
        definition.ValidateParachuteDefinition(jsonPath);
        if (definition.CatchPinLateralOffsetM > 0.0
            && (!double.IsFinite(definition.CatchPinSpringStiffnessNPerM)
                || definition.CatchPinSpringStiffnessNPerM <= 0.0))
            throw new InvalidDataException($"Invalid catch pin stiffness in '{jsonPath}'.");
        return definition;
    }

    private void ValidateParachuteDefinition(string source)
    {
        if (DragChute <= 0.0) return;
        if (!double.IsFinite(MinPressureDeploy) || MinPressureDeploy is < 0.0 or > 1.0)
            throw new InvalidDataException(
                $"Parachute part '{Id}' in '{source}' declares min_pressure_deploy "
                + $"{MinPressureDeploy}; it must be a sea-level pressure fraction in [0, 1].");
    }

    private void ValidateDockingDefinition(string source)
    {
        if (!IsDockingPort) return;
        bool finiteAxis = DockingAxisLocal is { Length: >= 3 }
            && DockingAxisLocal.Take(3).All(double.IsFinite);
        double axisMagnitudeSquared = finiteAxis
            ? DockingAxisLocal.Take(3).Sum(value => value * value)
            : 0.0;
        if (string.IsNullOrWhiteSpace(DockingNodeId)
            || AttachmentNodes.All(node =>
                !string.Equals(
                    node.Id, DockingNodeId, StringComparison.Ordinal))
            || !finiteAxis
            || axisMagnitudeSquared < 0.5
            || !double.IsFinite(DockingCaptureRangeM)
            || DockingCaptureRangeM <= 0.0
            || !double.IsFinite(DockingMaxCaptureSpeedMps)
            || DockingMaxCaptureSpeedMps <= 0.0
            || !double.IsFinite(DockingAlignmentToleranceDeg)
            || DockingAlignmentToleranceDeg is <= 0.0 or > 90.0)
            throw new InvalidDataException(
                $"Invalid docking port definition '{Id}' in '{source}'.");
    }

    public static Dictionary<string, PartDefinition> LoadAllFromDirectory(string dirPath)
    {
        var result = new Dictionary<string, PartDefinition>();
        foreach (var file in Directory.GetFiles(dirPath, "*.json"))
        {
            var def = LoadFromJson(file);
            result[def.Id] = def;
        }
        return result;
    }
}
