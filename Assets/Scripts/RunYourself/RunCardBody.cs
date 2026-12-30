using UnityEngine;

// "Your card" in Run it yourself (3D) (2026-12-30, Anders: running as oneself is running with 100 in everything, too easy
// against others): the player runs as the runner picked on the card.
//   Speed and Physics: how fast, by the same rules as in 2D (RunnerRules: physics in the forest, speed on hard ground,
//     women 82 %), so a card is exactly as fast in 3D as in 2D. A runner with 100 is as fast as the player otherwise is.
//   Physics: how soon one is tired: stumbles, falls and shaky hands come sooner (RunPlayer.fatigue). It takes no speed.
//   Technique: how hard the map and the compass are to read, and how well the direction is held (RunSkill).
public class RunCardBody
{
    public readonly CardData card;
    readonly float forest;

    public RunCardBody(CardData card)
    {
        this.card = card;
        forest = Mathf.Max(0.1f, RunnerRules.RaceSpeed(card) / 100f);
    }

    // The runner's top speed compared with one with 100, on ground of this grid speed
    public float SpeedOn(float groundSpeed) => forest * RunnerRules.SurfaceFactor(card.physics, card.sprintSpeed, groundSpeed);

    // How long the runner lasts compared with one with 100
    public float Lasts => Mathf.Lerp(0.3f, 1f, card.physics / 100f);

    // "Axel Granqvist   Physics 78   Speed 80   Technique 71"
    public string Text => card.RunnerName + "   Physics " + Mathf.RoundToInt(card.physics) + "   Speed " + card.SprintSpeedText
                          + "   Technique " + Mathf.RoundToInt(card.technique);
}
