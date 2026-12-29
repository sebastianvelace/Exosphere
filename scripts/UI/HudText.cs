namespace Exosphere.Game;

using Exosphere.Simulation.Flight;
using Exosphere.Simulation.Presentation;

/// <summary>Spanish for the flight display's fixed labels, keyed by the English text.</summary>
public static class HudText
{
    private static readonly Dictionary<string, string> Spanish = new(StringComparer.Ordinal)
    {
        ["FLIGHT"] = "VUELO", ["VERT SPEED"] = "VEL. VERTICAL", ["G-FORCE"] = "FUERZA G",
        ["DYN PRESS q"] = "PRESIÓN DINÁMICA", ["FLIGHT PITCH"] = "TRAYECTORIA", ["HEADING"] = "RUMBO",
        ["DOWNRANGE"] = "DISTANCIA", ["ORBIT / VEHICLE"] = "ÓRBITA Y VEHÍCULO", ["MASS"] = "MASA",
        ["STAGE Δv"] = "Δv DE ETAPA", ["LIQUID FUEL"] = "COMBUSTIBLE", ["OXIDIZER"] = "OXIDANTE",
        ["EVENT LOG"] = "EVENTOS", ["IMPACT"] = "IMPACTO", ["SUBORBITAL / IMPACT TRAJECTORY"] = "TRAYECTORIA DE IMPACTO",
        ["MAX-Q PASSED"] = "MAX-Q SUPERADO", ["SYSTEMS"] = "SISTEMAS", ["O2"] = "O₂", ["CO2"] = "CO₂",
        ["H2O"] = "AGUA", ["FOOD"] = "COMIDA", ["PWR"] = "ENERGÍA", ["TEMP"] = "TEMP.", ["COMM"] = "ENLACE",
        ["CONTROL LOST (STRUCT)"] = "CONTROL PERDIDO", ["CONTROL LIMITED"] = "CONTROL LIMITADO",
        ["SPEED"] = "VELOCIDAD", ["ALTITUDE"] = "ALTITUD", ["VERTICAL SPEED"] = "VEL. VERTICAL",
        ["THROTTLE"] = "ACELERADOR", ["THRUST / WEIGHT"] = "EMPUJE / PESO",
        ["NO ENGINES"] = "SIN MOTORES", ["LIFTOFF"] = "DESPEGUE", ["STAGE SEP"] = "SEPARACIÓN",
        ["ORBIT"] = "ÓRBITA", ["DEPLOY"] = "DESPLIEGUE", ["ENTRY"] = "REENTRADA", ["LANDING"] = "ATERRIZAJE",
        ["FLIP"] = "GIRO", ["WATER"] = "AGUA", ["BOOSTBACK"] = "RETORNO", ["COAST"] = "INERCIA",
        ["DESCENT"] = "DESCENSO", ["CATCH"] = "CAPTURA", ["TIME"] = "TIEMPO", ["SUN"] = "SOL",
        ["MAXIMUM"] = "MÁXIMO", ["DAY"] = "DÍA", ["NIGHT"] = "NOCHE", ["HORIZON"] = "HORIZONTE",
        ["FIRST STAGE"] = "PRIMERA ETAPA", ["SECOND STAGE"] = "SEGUNDA ETAPA", ["STAGE I"] = "ETAPA I", ["STAGE II"] = "ETAPA II",
        ["STAGE 1"] = "ETAPA 1", ["STAGE 2"] = "ETAPA 2", ["STAGE 3"] = "ETAPA 3", ["CENTER ENGINE CUTOFF"] = "CORTE DEL MOTOR CENTRAL",
        ["MOST ENGINES CUTOFF"] = "CORTE DE LA MAYORÍA", ["JETTISON"] = "SE DESPRENDE",
        ["ATLAS BOOSTER"] = "PROPULSORES DEL ATLAS", ["ATLAS SUSTAINER"] = "SUSTENTADOR DEL ATLAS",
        ["RETRO PACK"] = "RETROCOHETES", ["RETROROCKETS"] = "RETROCOHETES", ["LM DESCENT"] = "DESCENSO DEL LM",
        ["LM ASCENT"] = "ASCENSO DEL LM", ["ESCAPE TOWER"] = "TORRE DE ESCAPE", ["INTERSTAGE"] = "ANILLO ENTRE ETAPAS",
        ["FAIRING"] = "COFIA", ["SPACECRAFT"] = "NAVE", ["SERVICE MODULE"] = "MÓDULO DE SERVICIO",
        ["EQUIPMENT ADAPTER"] = "MÓDULO DE EQUIPOS",
        ["PRE-LAUNCH"] = "ANTES DEL DESPEGUE", ["COUNTDOWN"] = "CUENTA REGRESIVA", ["IGNITION"] = "ENCENDIDO",
        ["ASCENT"] = "ASCENSO", ["CUTOFF"] = "CORTE", ["SEPARATION"] = "SEPARACIÓN",
        ["AERO DESCENT"] = "DESCENSO AERODINÁMICO",
        ["PEAK HEATING"] = "CALENTAMIENTO MÁXIMO", ["FINAL DESCENT"] = "DESCENSO FINAL",
        ["RETRO BURN"] = "ENCENDIDO DE FRENADO", ["LANDED"] = "EN TIERRA", ["CAUGHT"] = "CAPTURADO",
        ["CRASHED"] = "VEHÍCULO PERDIDO", ["ENTRY INTERFACE"] = "INTERFAZ DE REENTRADA",
        ["TOUCHDOWN"] = "CONTACTO", ["VEHICLE LOST"] = "VEHÍCULO PERDIDO",
        ["ADVISORY"] = "AVISO", ["CAUTION"] = "PRECAUCIÓN", ["WARNING"] = "ADVERTENCIA", ["CRITICAL"] = "CRÍTICO",
        ["SUBORBITAL ASCENT"] = "ASCENSO SUBORBITAL", ["IMPACT TRAJECTORY"] = "TRAYECTORIA DE IMPACTO",
        ["CREW LOAD"] = "CARGA SOBRE LA TRIPULACIÓN", ["DYNAMIC PRESSURE"] = "PRESIÓN DINÁMICA",
        ["FUEL RESERVE"] = "RESERVA DE COMBUSTIBLE", ["OXIDIZER RESERVE"] = "RESERVA DE OXIDANTE",
        ["ENGINE OUT"] = "FALLA DE MOTOR", ["MANUAL"] = "MANUAL", ["PAUSE"] = "PAUSA", ["RESUME"] = "REANUDAR",
        ["VERTICAL M/S"] = "VERTICAL M/S", ["PITCH"] = "CABECEO", ["AOA"] = "ATAQUE", ["LOAD"] = "CARGA",
        ["TO PERIAPSIS"] = "AL PERIAPSIS", ["STAGE ΔV"] = "ΔV DE ETAPA", ["THROTTLE %"] = "ACELERADOR %",
        ["THRUST"] = "EMPUJE", ["FUEL"] = "COMBUSTIBLE", ["HEAT FLUX"] = "FLUJO TÉRMICO",
        ["ENGINES"] = "MOTORES", ["NO SIGNAL"] = "SIN SEÑAL", ["NO ATTITUDE"] = "SIN ORIENTACIÓN",
        ["HEIGHT ×10"] = "ALTURA ×10",
        ["PAYLOAD VIEW"] = "VER SATÉLITE", ["LIMIT"] = "LÍMITE", ["THERMAL"] = "ESCUDO TÉRMICO",
        ["TILES"] = "LOSETAS", ["HULL"] = "CASCO", ["SHIELD TO FLOW"] = "ESCUDO AL FLUJO",
        ["SHIELD OFF FLOW"] = "ESCUDO FUERA DEL FLUJO", ["TILE DAMAGE"] = "DAÑO EN LOSETAS",
        ["HORIZ SPEED"] = "VEL. HORIZONTAL", ["PEAK"] = "PICO", ["HIGH G"] = "CARGA ALTA",
        ["ACK"] = "CONFIRMADA", ["F2\u00A0ACK"] = "F2\u00A0CONFIRMA",
        ["NO RADIO CONTACT, ONBOARD CONTROL CONTINUES"] = "SIN CONTACTO DE RADIO, SIGUE EL CONTROL DE A BORDO",
        ["NO RADIO CONTACT, COMMANDS CANNOT REACH THE CRAFT"] = "SIN CONTACTO DE RADIO, LAS ÓRDENES NO LLEGAN A LA NAVE",
        ["NO RADIO CONTACT, COMMAND NOT SENT"] = "SIN CONTACTO DE RADIO, ORDEN NO ENVIADA",
        ["COMMAND DELAY"] = "RETRASO DE ÓRDENES",
        ["PLASMA BLACKOUT"] = "SILENCIO DE RADIO POR PLASMA", ["AUTOMATIC DESCENT"] = "Descenso automático",
        ["LEGS DOWN"] = "patas desplegadas", ["LANDING RESERVE"] = "reserva de aterrizaje", ["ACTION:"] = "ACCIÓN:",
        ["RELEASE FAIRING [SPACE]"] = "LIBERAR LA COFIA [ESPACIO]", ["STAGING"] = "SEPARACIÓN DE ETAPAS",
        ["DEORBIT BURN"] = "ENCENDIDO DE SALIDA DE ÓRBITA",
        ["Reduce thrust or adjust the flight profile"] = "Reducir empuje o ajustar el perfil de vuelo",
        ["Throttle down until aerodynamic load decreases"] = "Reducir empuje hasta que baje la carga aerodinámica",
        ["Review burn plan and reserve margin"] = "Revisar el plan de encendido y la reserva",
        ["Raise periapsis or prepare for entry"] = "Elevar el periapsis o preparar la reentrada",
        ["Verify guidance authority and remaining performance"] = "Verificar el guiado y el rendimiento restante",
        ["NO INJECTION FROM THIS ORBIT: THE CREW IS FLYING"] = "SIN INYECCIÓN DESDE ESTA ÓRBITA: VUELA LA TRIPULACIÓN",
        ["NO GUIDANCE IN THIS SAVE: THE CREW IS FLYING"] = "PARTIDA SIN GUÍA GUARDADA: VUELA LA TRIPULACIÓN",
        // Flight 14 exploration
        ["SKIP TO ENTRY"] = "IR A LA REENTRADA", ["CANCEL SKIP"] = "CANCELAR AVANCE", ["PAYLOAD"] = "SATÉLITE",
        ["Show each released satellite, then return to Starship"] = "Ver cada satélite liberado y volver a Starship",
        ["Flying on to entry. Cancel to pause where it is."] = "Avanza hasta la reentrada. Cancelar lo pausa donde esté.",
        ["Available once all 26 satellites are out. Flies on to entry, then pauses."] =
            "Disponible cuando salgan los 26 satélites. Avanza hasta la reentrada y se pausa.",
        ["WATER RESPONSE OBSERVED · SEALED-HULL ESTIMATE"] = "RESPUESTA EN EL AGUA OBSERVADA · CASCO SELLADO ESTIMADO",
        ["BOOSTER FTS RECORDED"] = "TERMINACIÓN DEL PROPULSOR REGISTRADA",
        ["BOOSTER RETURN UNRESOLVED"] = "REGRESO DEL PROPULSOR SIN RESOLVER",
        ["100 M DIAGNOSTIC COMPLETE · WATER CONTACT PENDING"] = "DIAGNÓSTICO A 100 M COMPLETO · FALTA EL CONTACTO CON EL AGUA",
        ["FLIGHT STOPPED"] = "VUELO DETENIDO", ["FTS RECORDED"] = "TERMINACIÓN REGISTRADA",
        ["VEHICLE LOST · RESTART TO EXPLORE AGAIN"] = "VEHÍCULO PERDIDO · REINICIAR PARA EXPLORAR DE NUEVO",
        ["ADVANCING TO ENTRY"] = "AVANZANDO HASTA LA REENTRADA", ["DEORBIT"] = "SALIDA DE ÓRBITA",
        ["It pauses by itself at entry. Cancel to pause now."] = "Se pausa solo al llegar a la reentrada. Cancelar lo pausa ahora.",
        ["FLIGHT VIEW HELD · LIVE TELEMETRY"] = "VISTA CONGELADA · TELEMETRÍA EN VIVO",
        ["ORBITAL COAST"] = "INERCIA ORBITAL", ["APPROACHING ENTRY"] = "CERCA DE LA REENTRADA",
        ["WATER ENTRY / ESTIMATE"] = "ENTRADA AL AGUA / ESTIMADA", ["HISTORICAL"] = "PERFIL HISTÓRICO",
        ["GULF SPLASHDOWN / ENGINEERING ESTIMATE"] = "AMERIZAJE EN EL GOLFO / ESTIMACIÓN DE INGENIERÍA",
        ["SUPER HEAVY RETURN · AUTOMATIC · ESTIMATED GUIDANCE"] = "REGRESO DE SUPER HEAVY · AUTOMÁTICO · GUIADO ESTIMADO",
        ["FLIGHT 14 EXPLORATION · AUTOMATIC · ESTIMATED GUIDANCE"] = "EXPLORACIÓN DEL VUELO 14 · AUTOMÁTICO · GUIADO ESTIMADO",
        ["STARSHIP FLIGHT 15 / ENTRY & CATCH"] = "STARSHIP VUELO 15 / REENTRADA Y CAPTURA",
        ["STARSHIP FLIGHT 15"] = "STARSHIP VUELO 15", ["STARSHIP FLIGHT 14 / EXPLORATION"] = "STARSHIP VUELO 14 / EXPLORACIÓN",
        ["SUPER HEAVY / FLIGHT 14 EXPLORATION"] = "SUPER HEAVY / EXPLORACIÓN DEL VUELO 14",
        ["WAITING FOR SEPARATION"] = "ESPERANDO LA SEPARACIÓN", ["WATER ENTRY"] = "ENTRADA AL AGUA",
        ["CONTACT OBSERVED"] = "CONTACTO OBSERVADO", ["BLOCKED"] = "DETENIDO",
        ["BURN DROPPED: VEHICLE CANNOT POINT"] = "ENCENDIDO CANCELADO: EL VEHÍCULO NO PUEDE ORIENTARSE",
    };

    /// <summary>Phase of the returning booster, or the diagnostic code that stopped it.</summary>
    public static string BoosterPhase(Flight14BoosterReturnController booster) =>
        booster.BlockReason?.ToUpperInvariant() ?? Get(booster.Phase switch
        {
            Flight14BoosterReturnPhase.WaitingForSeparation => "WAITING FOR SEPARATION",
            Flight14BoosterReturnPhase.WaterEntry => "WATER ENTRY",
            Flight14BoosterReturnPhase.ContactObserved => "CONTACT OBSERVED",
            _ => booster.Phase.ToString().ToUpperInvariant(),
        });

    /// <summary>A flight event with the name of the stage or the item: "S-IC CUTOFF", "CORTE · S-IC".</summary>
    public static string Event(FlightEvent flown)
    {
        string what = flown.Kind switch
        {
            FlightEventKind.Ignition => "IGNITION",
            FlightEventKind.CenterCutoff => "CENTER ENGINE CUTOFF",
            FlightEventKind.PartialCutoff => "MOST ENGINES CUTOFF",
            FlightEventKind.Cutoff => "CUTOFF",
            FlightEventKind.Separation => "SEPARATION",
            FlightEventKind.Jettison => "JETTISON",
            _ => "MAX-Q",
        };
        if (flown.Subject.Length == 0) return Get(what);
        return UserInterfaceSettings.Language == InterfaceLanguage.Spanish
            ? $"{Get(what)} · {Get(flown.Subject)}" : $"{flown.Subject} {what}";
    }

    /// <summary>A phase of the flight and the stage that flies it: "ASCENT / S-II".</summary>
    public static string During(string phase, string stage) =>
        stage.Length == 0 ? Get(phase) : $"{Get(phase)} / {Get(stage)}";

    /// <summary>The entry cue carries a countdown: "ENTRY INTERFACE in ~62m".</summary>
    public static string EntryCue(string cue)
    {
        const string prefix = "ENTRY INTERFACE in ";
        return UserInterfaceSettings.Language == InterfaceLanguage.Spanish && cue.StartsWith(prefix, StringComparison.Ordinal)
            ? $"{Get("ENTRY INTERFACE")} en {cue[prefix.Length..]}" : Get(cue);
    }

    public static string Get(string english) =>
        UserInterfaceSettings.Language == InterfaceLanguage.Spanish
            && Spanish.TryGetValue(english, out string? text) ? text : english;
}
