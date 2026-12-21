"""Render the rooftop stereo bed with the same loudness and seam as the other venues."""
import numpy as np

from render_ambience import N, RATE, TAU, drift, field, place, render


def rooftop(rng):
    gust = drift(rng, 3.2)
    wind = field(rng, 84, 290, .55) * (.22 + .44 * gust)
    wind += field(rng, 400, 1520) * (.07 + .19 * gust * drift(rng, .83))
    # Wind through the railing, a distant summer chorus and intermittent paper rustle.
    t = np.arange(N) / RATE
    chirp = (.54 + .46 * np.sin(TAU * (7.2 * t + .32 * np.sin(t))))[:, None]
    wind += field(rng, 3520, 4280) * chirp * (.02 + .065 * drift(rng, 2.45))
    wind += field(rng, 1550, 5180) * .15 * gust * drift(rng, .21) ** 3
    # Two municipal horns slowly spin up at different distances. Diffuse reflections
    # trail the fundamentals. Keep the mid-band and peak levels below the wind bed.
    for start, pan, pitch in [(3.5, -.46, 406), (5.1, .33, 390), (25, -.46, 406)]:
        s = t[:RATE * 13]
        rpm = np.sin(np.pi * s / 13) ** 2
        phase = TAU * np.cumsum(pitch * (.71 + .29 * rpm + .002 * np.sin(4 * s))) / RATE
        horn = (np.sin(phase) + .16 * np.sin(2 * phase) + .035 * np.sin(3 * phase)) * rpm ** 2
        place(wind, start, pan, .15 * horn)
        for _ in range(12):
            place(wind, start + rng.uniform(.08, .85), rng.uniform(-.8, .8), .014 * horn)
    return wind


if __name__ == "__main__":
    render("LastBell", rooftop(np.random.default_rng(2901)))
