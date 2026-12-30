// Back screen movies (docs/development/back-screen-movies.md): the motion of every shape and letter as a
// function of the time since the movie started, read from the motion table (BackScreenMovieBuilder). Shared
// by VVBC/Back Screen Movie Flat and VVBC/Back Screen Movie Text. Movie units, the middle of the screen = 0.
#ifndef VVBC_BACK_SCREEN_MOVIE_INCLUDED
#define VVBC_BACK_SCREEN_MOVIE_INCLUDED

#include "UnityCG.cginc"

// One row per element or wipe, columns below.
Texture2D<float4> _Motion;
// x, y: when the movie on the lower / centre screen started (Time.timeSinceLevelLoad = _Time.y).
// z, w: the team it is about, 0 = away, 1 = home.
float4 _UdonBackScreenMovieStart;
// x, y: a movie held still, time into it + 1 (the Editor's stills); 0 = it runs.
float4 _UdonBackScreenMovieHold;
half _Brightness;
// The colours of both teams as they are seen (StadiumColorsBehaviour), team * MOVIE_TEAM_ROLES + role
// (TeamColorRules); w = 0: not known, the movies keep their own colours.
#define MOVIE_TEAM_ROLES 16
float4 _UdonTeamColors[2 * MOVIE_TEAM_ROLES];

struct MovieVaryings
{
    float4 area : TEXCOORD0;     // position; half size of the screen
    float4 own : TEXCOORD1;      // inside the element's own clip: above the band's foot, below its head, left of the right edge, drawn so far
    float4 insideA : TEXCOORD2;  // inside a wipe: its low side, its high side, position in its circle (radius 1)
    float4 insideB : TEXCOORD3;
    float4 outside : TEXCOORD4;
};

float4 MovieCell(int row, int column) { return _Motion.Load(int3(column, row, 0)); }

float MovieSpan(float t, float from, float to) { return saturate((t - from) / max(to - from, 0.0001)); }

// 0 linear, 1 out, 2 in, 3 in and out, 4 out with a small overshoot, 5 an arc (a thrown ball's height).
float MovieEase(float k, float kind)
{
    if (kind < 0.5) return k;
    float q = 1.0 - k;
    if (kind < 1.5) return 1.0 - q * q * q * q;
    if (kind < 2.5) return k * k * k;
    if (kind < 3.5) return k < 0.5 ? 8.0 * k * k * k * k : 1.0 - 8.0 * q * q * q * q;
    if (kind < 4.5) return 1.0 - 2.4 * q * q * q + 1.4 * q * q;
    return sin(1.9 * k);
}

float MovieTime(float screen)
{
    float2 at = screen < 0.5 ? float2(_UdonBackScreenMovieStart.x, _UdonBackScreenMovieHold.x)
        : float2(_UdonBackScreenMovieStart.y, _UdonBackScreenMovieHold.y);
    return at.y > 0.0 ? at.y - 1.0 : _Time.y - at.x;
}

// A wipe: a slab with slanted sides (or rows) that opens and closes, cut by a circle when it has one.
float4 MovieWipe(int row, float t, float2 p)
{
    float4 span = MovieCell(row, 0);
    float4 low = MovieCell(row, 1);
    float4 high = MovieCell(row, 2);
    float4 disc = MovieCell(row, 3);
    float4 more = MovieCell(row, 4);
    float opening = MovieEase(MovieSpan(t, span.x, span.y), 3.0);
    float closing = MovieEase(MovieSpan(t, span.z, span.w), 3.0);
    float at = high.w > 0.5 ? p.y : p.x - low.w * p.y;
    float radius = disc.z + disc.w * opening + more.x * closing;
    float4 inside;
    inside.x = at - (low.x + low.y * opening + low.z * closing);
    inside.y = high.x + high.y * opening + high.z * closing - at;
    inside.zw = more.y > 0.5 ? (p - disc.xy) / max(radius, 0.001) : float2(0.0, 0.0);
    return inside;
}

// Where a vertex of an element is now. rest: its place once the element has arrived. progress: 0..1 along a
// line that is drawn (a seam). letter: the letter's place in its text. False = the element is not shown now.
bool MovieMove(int row, float2 rest, float progress, float letter, out float2 p, out MovieVaryings v)
{
    float4 arrival = MovieCell(row, 0);    // t0, t1, ease, from x
    float4 loop = MovieCell(row, 1);       // from y; loop speed, period, start
    float4 move = MovieCell(row, 2);       // t0, t1, ease, by x
    float4 size = MovieCell(row, 3);       // by y; scale from, to
    float4 grow = MovieCell(row, 4);       // t0, t1, ease
    float4 centre = MovieCell(row, 5);     // the scale's centre; shown from, until
    float4 wipes = MovieCell(row, 6);      // rows of the wipes it is inside of (2) and outside of; the screen
    float4 band = MovieCell(row, 7);       // foot, head; drawn t0, t1
    float4 edge = MovieCell(row, 8);       // right edge: from x, width, t0, t1
    float4 rise = MovieCell(row, 9);       // letters: t0, step, duration, distance (0 = they stand)
    float4 leave = MovieCell(row, 10);     // letters leaving: t0 (below 0 = they stay), step, duration; the colour (MovieTeamColor)
    float4 screen = MovieCell(row, 11);    // half size

    float t = MovieTime(wipes.w);
    p = centre.xy + (rest - centre.xy) * lerp(size.y, size.z, MovieEase(MovieSpan(t, grow.x, grow.y), grow.z));
    p += float2(arrival.w, loop.x) * (1.0 - MovieEase(MovieSpan(t, arrival.x, arrival.y), arrival.z));
    p += float2(move.w, size.x) * MovieEase(MovieSpan(t, move.x, move.y), move.z);
    if (loop.z > 0.0) p.x += sign(loop.y) * fmod(max(t - loop.w, 0.0) * abs(loop.y), loop.z);
    if (rise.w > 0.0)
    {
        float from = rise.x + letter * rise.y;
        p.y -= rise.w * (1.0 - MovieEase(MovieSpan(t, from, from + rise.z), 1.0));
        float until = leave.x + letter * leave.y;
        if (leave.x >= 0.0) p.y += rise.w * MovieEase(MovieSpan(t, until, until + leave.z), 2.0);
    }

    v.area = float4(p, screen.xy);
    v.own.x = p.y - band.x;
    v.own.y = band.y - p.y;
    v.own.z = edge.x + edge.y * MovieEase(MovieSpan(t, edge.z, edge.w), 1.0) - p.x;
    v.own.w = MovieEase(MovieSpan(t, band.z, band.w), 3.0) - progress;
    v.insideA = wipes.x < 0.0 ? float4(1.0, 1.0, 0.0, 0.0) : MovieWipe((int)(wipes.x + 0.5), t, p);
    v.insideB = wipes.y < 0.0 ? float4(1.0, 1.0, 0.0, 0.0) : MovieWipe((int)(wipes.y + 0.5), t, p);
    v.outside = wipes.z < 0.0 ? float4(-1.0, -1.0, 0.0, 0.0) : MovieWipe((int)(wipes.z + 0.5), t, p);
    return t >= centre.z && t < centre.w;
}

// A piece of confetti: it falls, sways, turns and flutters. piece: x, delay, speed, number; shape: turn, flutter,
// the corner from its middle. False = it has not started yet.
bool MovieFall(int row, float4 piece, float4 shape, out float2 p, out MovieVaryings v)
{
    float2 place = float2(0.0, 0.0);
    bool shown = MovieMove(row, place, 0.0, 0.0, p, v);
    float4 screen = MovieCell(row, 11);    // half size; the size of a piece
    float fallen = MovieTime(MovieCell(row, 6).w) - MovieCell(row, 5).z - piece.y;
    float2 corner = shape.zw * float2(1.0, cos(fallen * shape.y));
    float turn = fallen * shape.x;
    float2 around = float2(cos(turn), sin(turn));
    p = float2(piece.x + sin(fallen * 2.2 + piece.w) * 26.0, screen.y + screen.w * 2.0 - fallen * piece.z);
    p += float2(corner.x * around.x - corner.y * around.y, corner.x * around.y + corner.y * around.x);
    v.area.xy = p;
    float4 wipes = MovieCell(row, 6);
    float t = MovieTime(wipes.w);
    if (wipes.x >= 0.0) v.insideA = MovieWipe((int)(wipes.x + 0.5), t, p);
    if (wipes.y >= 0.0) v.insideB = MovieWipe((int)(wipes.y + 0.5), t, p);
    return shown && fallen >= 0.0;
}

// How much of the pixel is inside a side d away (movie units).
half MovieSide(float d) { return saturate(d / max(fwidth(d), 0.000001) + 0.5); }

half MovieInside(float4 wipe) { return min(min(MovieSide(wipe.x), MovieSide(wipe.y)), MovieSide(1.0 - length(wipe.zw))); }

half MovieCover(MovieVaryings v)
{
    float2 side = v.area.zw - abs(v.area.xy);
    half cover = min(MovieSide(side.x), MovieSide(side.y));
    cover = min(cover, min(min(MovieSide(v.own.x), MovieSide(v.own.y)), min(MovieSide(v.own.z), MovieSide(v.own.w))));
    cover = min(cover, min(MovieInside(v.insideA), MovieInside(v.insideB)));
    return min(cover, 1.0 - MovieInside(v.outside));
}

// An element in a team's colour: 1 + side * MOVIE_TEAM_ROLES + role; side 0 = away, 1 = home, 2 = the movie's
// team, 3 = the other one. 0 = its own colour c.
half3 MovieTeamColor(int row, half3 c)
{
    int code = (int)(MovieCell(row, 10).w + 0.5) - 1;
    if (code < 0) return c;
    int side = code / MOVIE_TEAM_ROLES;
    int role = code - side * MOVIE_TEAM_ROLES;
    float own = MovieCell(row, 6).w < 0.5 ? _UdonBackScreenMovieStart.z : _UdonBackScreenMovieStart.w;
    int team = side < 2 ? side : (own > 0.5) == (side == 2) ? 1 : 0;
    float4 found = _UdonTeamColors[team * MOVIE_TEAM_ROLES + role];
    return found.w > 0.5 ? (half3)found.rgb : c;
}

// Colours are kept as they are seen (sRGB bytes) in the vertices.
half3 MovieColor(half3 c)
{
#ifndef UNITY_COLORSPACE_GAMMA
    c = GammaToLinearSpace(c);
#endif
    return c * _Brightness;
}

// A place outside the picture, the same for all corners: nothing is drawn.
#define MOVIE_NOWHERE float4(2.0, 2.0, 2.0, 1.0)

#endif
