using System.Collections.Generic;

namespace PvpStats.Helpers;

/// <summary>
/// What each PvP action typically hits a player for: the median of its direct
/// hits over a few hundred logged Crystalline Conflict matches, leaving out
/// hits that were guarded or nullified. Used to put a number on a hit that an
/// invulnerability nullified, where the game reports no damage at all.
/// Generated from combat logs; an action missing here falls back on what it
/// has been seen doing in the current match.
/// </summary>
public static class TypicalDamageData {
    public static readonly IReadOnlyDictionary<uint, uint> Actions = new Dictionary<uint, uint> {
        { 28725, 27000 }, //Elemental Impact
        { 28726, 30000 }, //Self-destruct
        { 28729, 15000 }, //Biting Wind
        { 29058, 5000 }, //Fast Blade
        { 29059, 6000 }, //Riot Blade
        { 29061, 9000 }, //Atonement
        { 29062, 8000 }, //Holy Spirit
        { 29065, 2000 }, //Intervene
        { 29068, 9666 }, //Holy Sheltron
        { 29071, 10395 }, //Blade of Faith
        { 29072, 12000 }, //Blade of Truth
        { 29073, 13000 }, //Blade of Valor
        { 29074, 5198 }, //Heavy Swing
        { 29075, 6300 }, //Maim
        { 29076, 7350 }, //Storm's Path
        { 29077, 12600 }, //Inner Chaos
        { 29078, 10000 }, //Fell Cleave
        { 29079, 4864 }, //Onslaught
        { 29080, 9555 }, //Orogeny
        { 29084, 8000 }, //Primal Rend
        { 29085, 5000 }, //Hard Slash
        { 29086, 6000 }, //Syphon Strike
        { 29087, 7000 }, //Souleater
        { 29091, 6000 }, //Shadowbringer
        { 29092, 2000 }, //Plunge
        { 29096, 6000 }, //Salt and Darkness
        { 29097, 14018 }, //Eventide
        { 29098, 5250 }, //Keen Edge
        { 29099, 6534 }, //Brutal Shell
        { 29100, 7350 }, //Solid Barrel
        { 29101, 8400 }, //Burst Strike
        { 29102, 7567 }, //Gnashing Fang
        { 29103, 8400 }, //Savage Claw
        { 29104, 9108 }, //Wicked Talon
        { 29107, 4200 }, //Hypervelocity
        { 29108, 4364 }, //Jugular Rip
        { 29109, 4356 }, //Abdomen Tear
        { 29110, 4251 }, //Eye Gouge
        { 29123, 2000 }, //Rough Divide
        { 29128, 8800 }, //Blasting Zone
        { 29131, 13200 }, //Terminal Trigger
        { 29223, 6000 }, //Glare III
        { 29226, 12000 }, //Afflatus Misery
        { 29229, 6000 }, //Seraph Strike
        { 29230, 18000 }, //Afflatus Purgation
        { 29231, 6000 }, //Broil IV
        { 29242, 6000 }, //Fall Malefic
        { 29244, 8000 }, //Gravity II
        { 29246, 6000 }, //Fall Malefic
        { 29248, 8000 }, //Gravity II
        { 29253, 10000 }, //Macrocosmos
        { 29256, 6300 }, //Dosis III
        { 29259, 10000 }, //Phlegma III
        { 29260, 12000 }, //Pneuma
        { 29262, 2000 }, //Toxikon
        { 29263, 7360 }, //Toxikon II
        { 29391, 6300 }, //Powerful Shot
        { 29392, 9356 }, //Pitch Perfect
        { 29393, 8347 }, //Apex Arrow
        { 29394, 10500 }, //Blast Arrow
        { 29399, 4725 }, //Repelling Shot
        { 29402, 6000 }, //Blast Charge
        { 29404, 15102 }, //Scattergun
        { 29405, 19872 }, //Drill
        { 29406, 4048 }, //Bioblaster
        { 29407, 10800 }, //Air Anchor
        { 29408, 12000 }, //Chain Saw
        { 29410, 9000 }, //Wildfire
        { 29411, 18000 }, //Wildfire
        { 29413, 8000 }, //Aether Mortar
        { 29415, 40000 }, //Marksman's Spite
        { 29416, 5000 }, //Cascade
        { 29417, 7000 }, //Fountain
        { 29418, 7000 }, //Reverse Cascade
        { 29419, 9000 }, //Fountainfall
        { 29420, 12000 }, //Saber Dance
        { 29421, 12000 }, //Starfall Dance
        { 29423, 2310 }, //Honing Ovation
        { 29424, 3300 }, //Honing Ovation
        { 29425, 4500 }, //Honing Ovation
        { 29426, 5801 }, //Honing Ovation
        { 29427, 8000 }, //Honing Ovation
        { 29428, 6000 }, //Fan Dance
        { 29475, 6000 }, //Dragon Kick
        { 29476, 6500 }, //Twin Snakes
        { 29477, 7000 }, //Demolish
        { 29478, 17496 }, //Phantom Rush
        { 29481, 4000 }, //Rising Phoenix
        { 29483, 9068 }, //Earth's Reply
        { 29485, 12000 }, //Meteodrive
        { 29486, 5000 }, //Raiden Thrust
        { 29487, 6000 }, //Fang and Claw
        { 29488, 6901 }, //Wheeling Thrust
        { 29489, 10000 }, //Heavens' Thrust
        { 29490, 9000 }, //Chaotic Spring
        { 29491, 5000 }, //Geirskogul
        { 29492, 9817 }, //Nastrond
        { 29493, 6000 }, //High Jump
        { 29495, 14792 }, //Wyrmwind Thrust
        { 29496, 3000 }, //Horrid Roar
        { 29498, 31104 }, //Sky Shatter
        { 29500, 5000 }, //Spinning Edge
        { 29501, 6000 }, //Gust Slash
        { 29502, 7000 }, //Aeolian Edge
        { 29503, 12000 }, //Assassinate
        { 29504, 5000 }, //Goka Mekkyaku
        { 29505, 8000 }, //Fuma Shuriken
        { 29506, 18000 }, //Hyosho Ranryu
        { 29510, 6000 }, //Forked Raiju
        { 29515, 12243 }, //Seiton Tenchu
        { 29516, 12000 }, //Seiton Tenchu
        { 29517, 5000 }, //Spinning Edge
        { 29518, 5000 }, //Gust Slash
        { 29519, 5000 }, //Aeolian Edge
        { 29520, 5000 }, //Assassinate
        { 29521, 2500 }, //Fuma Shuriken
        { 29522, 5000 }, //Forked Raiju
        { 29523, 6000 }, //Yukikaze
        { 29524, 6000 }, //Gekko
        { 29525, 6000 }, //Kasha
        { 29526, 6000 }, //Hyosetsu
        { 29527, 8000 }, //Mangetsu
        { 29528, 8000 }, //Oka
        { 29530, 9979 }, //Ogi Namikiri
        { 29531, 10323 }, //Kaeshi: Namikiri
        { 29532, 3000 }, //Hissatsu: Soten
        { 29535, 2000 }, //Mineuchi
        { 29537, 54000 }, //Zantetsuken
        { 29538, 5000 }, //Slice
        { 29539, 6000 }, //Waxing Slice
        { 29540, 7000 }, //Infernal Slice
        { 29543, 12000 }, //Void Reaping
        { 29544, 12000 }, //Cross Reaping
        { 29545, 9200 }, //Harvest Moon
        { 29546, 14700 }, //Plentiful Harvest
        { 29547, 4000 }, //Grim Swathe
        { 29548, 6000 }, //Lemure's Slice
        { 29554, 16000 }, //Communio
        { 29557, 4950 }, //Relentless Rush
        { 29558, 4500 }, //Honing Dance
        { 29559, 3000 }, //Hollow Nozuchi
        { 29603, 8310 }, //Death Warrant
        { 29649, 6750 }, //Fire
        { 29650, 11250 }, //Fire IV
        { 29651, 15000 }, //Flare
        { 29653, 4500 }, //Blizzard
        { 29654, 7500 }, //Blizzard IV
        { 29655, 10000 }, //Freeze
        { 29657, 15000 }, //Burst
        { 29658, 12000 }, //Xenoglossy
        { 29663, 9000 }, //Paradox
        { 29664, 6000 }, //Ruin III
        { 29665, 8000 }, //Astral Impulse
        { 29666, 6000 }, //Fountain of Fire
        { 29667, 6000 }, //Crimson Cyclone
        { 29668, 11072 }, //Crimson Strike
        { 29669, 9000 }, //Slipstream
        { 29671, 12000 }, //Mountain Buster
        { 29675, 19440 }, //Megaflare
        { 29676, 8000 }, //Wyrmwave
        { 29681, 4000 }, //Scarlet Flame
        { 29699, 3150 }, //Corps-a-corps
        { 29700, 3240 }, //Displacement
        { 29707, 6000 }, //Fleeting Raiju
        { 29708, 5000 }, //Fleeting Raiju
        { 29736, 8096 }, //Chaotic Cyclone
        { 29738, 6000 }, //Shadowbringer
        { 30896, 9000 }, //Fire III
        { 30897, 6000 }, //Blizzard III
        { 32364, 30000 }, //Tatami Twist
        { 32365, 99998 }, //Tsujigiri
        { 39157, 5000 }, //Steel Fangs
        { 39158, 5000 }, //Piercing Fangs
        { 39159, 6000 }, //Hunter's Sting
        { 39160, 6000 }, //Swiftskin's Sting
        { 39161, 7000 }, //Barbarous Bite
        { 39163, 7000 }, //Ravenous Bite
        { 39166, 10000 }, //Bloodcoil
        { 39167, 10000 }, //Sanguine Feast
        { 39168, 8000 }, //Uncoiled Fury
        { 39169, 8678 }, //First Generation
        { 39170, 8100 }, //Second Generation
        { 39171, 8500 }, //Third Generation
        { 39172, 8400 }, //Fourth Generation
        { 39173, 12000 }, //Ouroboros
        { 39174, 4000 }, //Death Rattle
        { 39175, 4000 }, //Twinfang Bite
        { 39176, 4000 }, //Twinblood Bite
        { 39177, 4000 }, //Uncoiled Twinfang
        { 39178, 4000 }, //Uncoiled Twinblood
        { 39179, 4449 }, //First Legacy
        { 39180, 4500 }, //Second Legacy
        { 39181, 4400 }, //Third Legacy
        { 39182, 4400 }, //Fourth Legacy
        { 39187, 12000 }, //Backlash
        { 39188, 12390 }, //Furious Backlash
        { 39190, 15000 }, //World-swallower
        { 39191, 5103 }, //Fire in Red
        { 39192, 6300 }, //Aero in Green
        { 39193, 7084 }, //Water in Blue
        { 39194, 7000 }, //Blizzard in Cyan
        { 39195, 8400 }, //Stone in Yellow
        { 39196, 9000 }, //Thunder in Magenta
        { 39198, 9000 }, //Holy in White
        { 39199, 12600 }, //Comet in Black
        { 39205, 9600 }, //Pom Muse
        { 39206, 8400 }, //Winged Muse
        { 39207, 8000 }, //Clawed Muse
        { 39208, 8000 }, //Fanged Muse
        { 39216, 16000 }, //Star Prism
        { 39782, 14000 }, //Mog of the Ages
        { 39783, 14000 }, //Retribution of the Madeen
        { 41428, 10000 }, //Supplication
        { 41429, 11000 }, //Sepulchre
        { 41430, 8000 }, //Shield Smite
        { 41431, 4000 }, //Imperator
        { 41432, 10120 }, //Primal Ruination
        { 41433, 6000 }, //Primal Wrath
        { 41434, 6949 }, //Scarlet Delirium
        { 41435, 8378 }, //Comeuppance
        { 41436, 9796 }, //Torcleaver
        { 41437, 16000 }, //Disesteem
        { 41438, 7276 }, //Impalement
        { 41442, 4251 }, //Fated Brand
        { 41444, 8000 }, //Leaping Opo
        { 41445, 8500 }, //Rising Raptor
        { 41446, 9000 }, //Pouncing Coeurl
        { 41448, 10200 }, //Fire's Reply
        { 41449, 7380 }, //Drakesbane
        { 41450, 15000 }, //Starcross
        { 41451, 2000 }, //Dokumori
        { 41452, 2750 }, //Zesho Meppo
        { 41453, 2700 }, //Zesho Meppo
        { 41454, 10000 }, //Tendo Setsugekka
        { 41455, 10000 }, //Tendo Kaeshi Setsugekka
        { 41456, 8000 }, //Executioner's Guillotine
        { 41458, 12000 }, //Perfectio
        { 41464, 9450 }, //Harmonic Arrow
        { 41465, 6300 }, //Harmonic Arrow
        { 41466, 5250 }, //Harmonic Arrow
        { 41467, 11550 }, //Encore of Light
        { 41468, 8000 }, //Blazing Shot
        { 41469, 13500 }, //Full Metal Field
        { 41472, 16000 }, //Dance of the Dawn
        { 41473, 12420 }, //High Fire II
        { 41474, 8694 }, //High Blizzard II
        { 41477, 4500 }, //Wreath of Fire
        { 41480, 20000 }, //Flare Star
        { 41481, 20000 }, //Frost Star
        { 41482, 8000 }, //Ruin IV
        { 41483, 5000 }, //Necrotize
        { 41484, 10000 }, //Deathflare
        { 41485, 7500 }, //Brand of Purgatory
        { 41486, 6000 }, //Jolt III
        { 41487, 6000 }, //Grand Impact
        { 41488, 5696 }, //Enchanted Riposte
        { 41489, 6600 }, //Enchanted Zwerchhau
        { 41490, 7560 }, //Enchanted Redoublement
        { 41491, 8464 }, //Scorch
        { 41492, 8000 }, //Resolution
        { 41493, 4149 }, //Vice of Thorns
        { 41495, 10800 }, //Prefulgence
        { 41498, 12600 }, //Southern Cross
        { 41499, 9000 }, //Glare IV
        { 41500, 9000 }, //Seraphic Halo
        { 41505, 6000 }, //Lord of Crowns
        { 41508, 7290 }, //Oracle
        { 41509, 8000 }, //Wind's Reply
        { 41511, 8483 }, //Fated Circle
        { 41577, 6300 }, //Zanshin
        { 41658, 12000 }, //Psyche
        { 41964, 4725 }, //Harmonic Arrow
        { 42194, 10000 }, //Confiteor
    };
}
