namespace Exosphere.Game;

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
        ["PRE-LAUNCH"] = "ANTES DEL DESPEGUE", ["COUNTDOWN"] = "CUENTA REGRESIVA", ["IGNITION"] = "ENCENDIDO",
        ["ASCENT / SUPER HEAVY"] = "ASCENSO CON SUPER HEAVY", ["SEPARATION"] = "SEPARACIÓN",
        ["ASCENT / UPPER STAGE"] = "ASCENSO CON LA ETAPA SUPERIOR", ["AERO DESCENT"] = "DESCENSO AERODINÁMICO",
        ["PEAK HEATING"] = "CALENTAMIENTO MÁXIMO", ["FINAL DESCENT"] = "DESCENSO FINAL",
        ["RETRO BURN"] = "ENCENDIDO DE FRENADO", ["LANDED"] = "EN TIERRA", ["CAUGHT"] = "CAPTURADO",
        ["CRASHED"] = "VEHÍCULO PERDIDO", ["SHIP IGNITION"] = "ENCENDIDO DE SHIP", ["ENTRY INTERFACE"] = "INTERFAZ DE REENTRADA",
        ["TOUCHDOWN"] = "CONTACTO", ["VEHICLE LOST"] = "VEHÍCULO PERDIDO", ["SECO / ORBIT"] = "SECO / ÓRBITA",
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
        ["PLASMA BLACKOUT"] = "SILENCIO DE RADIO POR PLASMA", ["AUTOMATIC DESCENT"] = "Descenso automático",
        ["LEGS DOWN"] = "patas desplegadas", ["LANDING RESERVE"] = "reserva de aterrizaje", ["ACTION:"] = "ACCIÓN:",
        ["DEORBIT BURN"] = "ENCENDIDO DE SALIDA DE ÓRBITA",
        ["Reduce thrust or adjust the flight profile"] = "Reducir empuje o ajustar el perfil de vuelo",
        ["Throttle down until aerodynamic load decreases"] = "Reducir empuje hasta que baje la carga aerodinámica",
        ["Review burn plan and reserve margin"] = "Revisar el plan de encendido y la reserva",
        ["Raise periapsis or prepare for entry"] = "Elevar el periapsis o preparar la reentrada",
        ["Verify guidance authority and remaining performance"] = "Verificar el guiado y el rendimiento restante",
    };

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
