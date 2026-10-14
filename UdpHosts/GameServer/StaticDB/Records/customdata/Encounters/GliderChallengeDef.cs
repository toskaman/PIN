using System.Collections.Generic;
using System.Numerics;

namespace GameServer.StaticDB.Records.customdata.Encounters;

public record GliderChallengeDef : IEncounterDef
{
    public uint Id { get; set; }
    public uint ZoneId { get; set; }
    public uint RegistrarDeployableId { get; set; }
    public uint MissionId { get; set; }
    public uint LeaderboardId { get; set; }
    public uint Label { get; set; }
    public string Comment { get; set; } = string.Empty;
    public SpawnPose Start { get; set; }
    public SpawnPose Finish { get; set; }
    public uint TimeLimitMs { get; set; } = 90_000;
    public uint GoldTimeMs { get; set; } = 45_000;
    public uint SilverTimeMs { get; set; } = 60_000;
    public uint BronzeTimeMs { get; set; } = 75_000;

    private static readonly Dictionary<uint, GliderChallengeDef> BuiltinByRegistrar = new()
    {
        [2525] = new GliderChallengeDef { Id = 1, ZoneId = 448, RegistrarDeployableId = 2525, MissionId = 673, LeaderboardId = 673, Label = 156505, Comment = "Copa Cruisin'", Start = new SpawnPose { Position = new Vector3(185f, 275f, 493f), Orientation = Quaternion.Identity }, Finish = new SpawnPose { Position = new Vector3(210f, 320f, 405f), Orientation = Quaternion.Identity }, TimeLimitMs = 80000, GoldTimeMs = 40000, SilverTimeMs = 55000, BronzeTimeMs = 70000 },
        [2526] = new GliderChallengeDef { Id = 2, ZoneId = 448, RegistrarDeployableId = 2526, MissionId = 674, LeaderboardId = 674, Label = 141983, Comment = "Shanty Streamline", Start = new SpawnPose { Position = new Vector3(-1455f, 355f, 542f), Orientation = Quaternion.Identity }, Finish = new SpawnPose { Position = new Vector3(-1218f, 587f, 492f), Orientation = Quaternion.Identity }, TimeLimitMs = 90000, GoldTimeMs = 45000, SilverTimeMs = 60000, BronzeTimeMs = 75000 },
        [2527] = new GliderChallengeDef { Id = 3, ZoneId = 448, RegistrarDeployableId = 2527, MissionId = 675, LeaderboardId = 675, Label = 151665, Comment = "Pinpoint", Start = new SpawnPose { Position = new Vector3(-1648f, 1465f, 642f), Orientation = Quaternion.Identity }, Finish = new SpawnPose { Position = new Vector3(-1743f, 1304f, 510f), Orientation = Quaternion.Identity }, TimeLimitMs = 75000, GoldTimeMs = 35000, SilverTimeMs = 50000, BronzeTimeMs = 65000 },
        [2528] = new GliderChallengeDef { Id = 4, ZoneId = 1030, RegistrarDeployableId = 2528, MissionId = 676, LeaderboardId = 676, Label = 262787, Comment = "Dredge Drift", Start = new SpawnPose { Position = new Vector3(-450f, -225f, 738f), Orientation = Quaternion.Identity }, Finish = new SpawnPose { Position = new Vector3(-500f, -200f, 735f), Orientation = Quaternion.Identity }, TimeLimitMs = 85000, GoldTimeMs = 40000, SilverTimeMs = 55000, BronzeTimeMs = 70000 },
        [2529] = new GliderChallengeDef { Id = 5, ZoneId = 1030, RegistrarDeployableId = 2529, MissionId = 677, LeaderboardId = 677, Label = 262728, Comment = "Spire Spiral", Start = new SpawnPose { Position = new Vector3(685f, 465f, 726f), Orientation = Quaternion.Identity }, Finish = new SpawnPose { Position = new Vector3(640f, 480f, 715f), Orientation = Quaternion.Identity }, TimeLimitMs = 90000, GoldTimeMs = 45000, SilverTimeMs = 60000, BronzeTimeMs = 75000 },
        [2530] = new GliderChallengeDef { Id = 6, ZoneId = 1030, RegistrarDeployableId = 2530, MissionId = 678, LeaderboardId = 678, Label = 201540, Comment = "Dust Eater", Start = new SpawnPose { Position = new Vector3(493f, -1014f, 762f), Orientation = Quaternion.Identity }, Finish = new SpawnPose { Position = new Vector3(550f, -1100f, 740f), Orientation = Quaternion.Identity }, TimeLimitMs = 95000, GoldTimeMs = 50000, SilverTimeMs = 65000, BronzeTimeMs = 80000 },
        [2531] = new GliderChallengeDef { Id = 7, ZoneId = 162, RegistrarDeployableId = 2531, MissionId = 679, LeaderboardId = 679, Label = 202626, Comment = "Lava Lounge", Start = new SpawnPose { Position = new Vector3(825f, -220f, 87f), Orientation = Quaternion.Identity }, Finish = new SpawnPose { Position = new Vector3(850f, -200f, 85f), Orientation = Quaternion.Identity }, TimeLimitMs = 85000, GoldTimeMs = 40000, SilverTimeMs = 55000, BronzeTimeMs = 70000 },
        [2532] = new GliderChallengeDef { Id = 8, ZoneId = 162, RegistrarDeployableId = 2532, MissionId = 680, LeaderboardId = 680, Label = 201665, Comment = "Fire Whiplash", Start = new SpawnPose { Position = new Vector3(1222f, 475f, 72f), Orientation = Quaternion.Identity }, Finish = new SpawnPose { Position = new Vector3(1200f, 450f, 72f), Orientation = Quaternion.Identity }, TimeLimitMs = 90000, GoldTimeMs = 45000, SilverTimeMs = 60000, BronzeTimeMs = 75000 },
        [2533] = new GliderChallengeDef { Id = 9, ZoneId = 162, RegistrarDeployableId = 2533, MissionId = 681, LeaderboardId = 681, Label = 324601, Comment = "Upheaval", Start = new SpawnPose { Position = new Vector3(516f, 657f, 137f), Orientation = Quaternion.Identity }, Finish = new SpawnPose { Position = new Vector3(520f, -10f, 175f), Orientation = Quaternion.Identity }, TimeLimitMs = 100000, GoldTimeMs = 55000, SilverTimeMs = 70000, BronzeTimeMs = 85000 }
    };

    public static GliderChallengeDef GetBuiltin(uint registrarDeployableId) => BuiltinByRegistrar.GetValueOrDefault(registrarDeployableId);
}
