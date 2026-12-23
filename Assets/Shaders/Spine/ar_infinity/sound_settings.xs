module ar_infinity.sound_settings;
using ui.setting_rows as rows;
using engine.input as input;

// Volumes and timing of the song and the hit sounds, with the hit sounds' key. A world plays them as `Sound` says.

/// What the rows start at. A new volume from outside moves its slider.
[Default(0.8)] uniform float volume;
[Default(0.5)] uniform float hitVolume;
/// Seconds the map is ahead of the song as decoded here, measured from the song's attacks against the map's hit times. 12 ms is the
/// start of an mp3 that the engine leaves out, and 15 ms an offset osu! has always had on Windows.
[Default(0.038)] uniform float songOffset;
/// Seconds a hit sound is asked for before its note, as it is heard that much later than the frame that asks.
[Default(0.016)] uniform float hitLead;

/// `volume` changes when its slider is let go, as a new volume starts the song again from where it is.
/// `own` plays the map's own samples where it has them, and else the skin's.
public singleton Sound { float volume; bool hits; bool own; float hitVolume; float offset; float lead; }
singleton Rows { Entity volume; Entity hits; Entity own; Entity hitVolume; Entity offset; Entity lead; float lastVolume = -1; }

public void build(Entity parent)
{
    Sound.volume = volume; Sound.hits = true; Sound.own = true; Sound.hitVolume = hitVolume; Sound.offset = songOffset; Sound.lead = hitLead;
    Entity group = rows.addGroup(parent, "Sound", rows.IconSound);
    Rows.volume = rows.addSlider(group, "Song", rows.Percent, volume, 0, 1);
    Rows.hits = rows.addSwitch(group, "Hit sounds  (6)", true);
    Rows.own = rows.addSwitch(group, "The map's own hit sounds", true);
    Rows.hitVolume = rows.addSlider(group, "Hit sound volume", rows.Percent, hitVolume, 0, 1);
    Rows.offset = rows.addSlider(group, "Map ahead of the song by", rows.Milliseconds, songOffset, -0.1, 0.2);
    Rows.lead = rows.addSlider(group, "Hit sounds early by", rows.Milliseconds, hitLead, 0, 0.1);
}

public void Apply()
{
    if (!rows.isMade(Rows.lead)) return;
    if (volume != Rows.lastVolume) { Rows.lastVolume = volume; rows.setValue(Rows.volume, volume); }
    if (input.keyPressed(input.Key1 + 5)) rows.turn(Rows.hits);
    if (!rows.isHeld(Rows.volume)) Sound.volume = rows.valueOf(Rows.volume);
    Sound.hits = rows.isOn(Rows.hits);
    Sound.own = rows.isOn(Rows.own);
    Sound.hitVolume = rows.valueOf(Rows.hitVolume);
    Sound.offset = rows.valueOf(Rows.offset);
    Sound.lead = rows.valueOf(Rows.lead);
}
