"""Makes cases.json: the bar starts of songs with later tempos and meters, worked out here with exact fractions and not by AMPLE's own code, and the
readings of their text, written by hand. Read by SongClockTests (tests/Ample.Language.Tests) and web/lib/test/song-clock.test.mjs."""
from fractions import Fraction as F
from math import floor, sqrt
import json
import os
import random
def clock(tempo, meter, entries, rate):
    """entries: ('t',bar,beat(F from1),tempo F, over) / ('m',bar,n,d). Returns frame(bar,quarters F)"""
    ms=[(1,*meter)]+sorted((e[1],e[2],e[3]) for e in entries if e[0]=='m')
    def q(bar):
        s=F(0)
        for i,(b,n,d) in enumerate(ms):
            nb=ms[i+1][0] if i+1<len(ms) else None
            top=bar if nb is None or bar<nb else nb
            if bar>b: s+=(top-b)*F(4*n,d)
            if nb is None or bar<nb: break
        return s
    ts=sorted(((q(e[1])+e[2]-1,e) for e in entries if e[0]=='t'),key=lambda x:x[0])
    segs=[(F(0),F(0),F(tempo),F(tempo),F(0))] # quarter, frame, from,to, rampframes
    def advance(seg,qu):
        Q,f,a,b,T=seg
        return f+(qu-Q)*60*rate/b
    for qu,e in ts:
        last=segs[-1]
        f=advance(last,qu)
        a=last[3]
        if e[4]:
            endq=q(e[1]+e[4])+e[2]-1
            T=(endq-qu)*120*rate/(a+e[3])
            segs.append((qu,f,a,F(e[3]),T)); segs.append((endq,f+T,F(e[3]),F(e[3]),F(0)))
        else: segs.append((qu,f,F(e[3]),F(e[3]),F(0)))
    def frame(bar,qu=F(0)):
        x=q(bar)+qu
        s=[s for s in segs if s[0]<=x][-1]
        Q,f,a,b,T=s
        d=x-Q
        if a==b or T==0: return floor(f+d*60*rate/b)
        # quarters(t)=(a t+(b-a)t^2/(2T))/(60 rate) <= d ; largest integer frame
        want=d*60*rate
        g=lambda fr:(lambda t:a*t+(b-a)*t*t/(2*T))(F(fr)-f)
        fa,ba=float(a),float(b)
        t=2*float(want)/(fa+sqrt(max(0,fa*fa+2*(ba-fa)*float(want)/float(T))))
        fr=floor(float(f)+t)
        while fr>f and g(fr)>want: fr-=1
        while g(fr+1)<=want: fr+=1
        return fr
    return frame

def beat(b):
    if b == 1: return ''
    return ':' + (('%.3f' % float(b)).rstrip('0').rstrip('.') if 1000 % b.denominator == 0 else '%d/%d' % (b.numerator, b.denominator))


def text_of(e):
    if e[0] == 'm': return 'meter %d/%d at %d' % (e[2], e[3], e[1])
    tempo = ('%.4f' % float(e[3])).rstrip('0').rstrip('.')
    return 'tempo %s at %d%s%s' % (tempo, e[1], beat(e[2]), ' over %d' % e[4] if e[4] else '')


def case(name, tempo, meter, entries, bars, rate=44100, places=()):
    f = clock(F(str(tempo)), meter, entries, rate)
    line = 'composition "x" { ample 4  tempo %s  meter %d/%d  %s  master-seed 1 }' % (tempo, meter[0], meter[1], '  '.join(text_of(e) for e in entries))
    return {'name': name, 'song': line, 'rate': rate, 'bars': [[b, f(b)] for b in bars],
            'places': [[b, micro, f(b, F(micro, 1000000))] for b, micro in places]}


ONE = F(1)
clocks = [
    case('T-02 a tempo at a bar', 120, (4, 4), [('t', 3, ONE, F(140), 0)], [1, 2, 3, 4, 100], places=[(3, 1000000), (3, 2500000)]),
    case('T-03 a tempo inside a bar', 120, (4, 4), [('t', 2, F(3), F(140), 0)], [2, 3, 4], places=[(2, 2000000), (2, 3000000)]),
    case('T-04 a tempo on its way', 120, (4, 4), [('t', 1, ONE, F(240), 2)], [1, 2, 3, 4], places=[(1, 1000000), (2, 1500000), (3, 1)]),
    case('T-07 another meter', 120, (4, 4), [('m', 9, 7, 8)], [8, 9, 10, 11], places=[(9, 3000000)]),
    case('T-06 no drift', 133.7, (4, 4), [('t', 2, ONE, F('133.7') + F(1, 10), 0)], [2, 3, 2000, 2001]),
    case('all kinds', 125, (4, 4), [('t', 17, ONE, F(140), 0), ('t', 33, ONE, F(90), 4), ('m', 9, 7, 8), ('m', 11, 4, 4)], [9, 10, 11, 17, 33, 34, 35, 36, 37, 38]),
    case('a beat that is a third', 90, (3, 4), [('t', 2, F(5, 3), F(200), 0)], [2, 3], places=[(2, 666667)]),
]
chance = random.Random(20261222)
for n in range(40):
    entries, bar = [], 1
    for _ in range(chance.randint(1, 6)):
        bar += chance.randint(1, 6)
        if chance.random() < 0.35:
            entries.append(('m', bar, chance.choice([2, 3, 5, 6, 7, 9, 11]), chance.choice([4, 8])))
        else:
            over = chance.randint(1, 5) if chance.random() < 0.4 else 0
            entries.append(('t', bar, ONE, F(chance.randint(2000, 30000), 100), over))
            bar += over
    meters = [e for e in entries if e[0] == 'm']
    entries = [e for e in entries if e[0] == 't'] + meters
    clocks.append(case('random %d' % n, chance.randint(20, 300), chance.choice([(4, 4), (3, 4), (7, 8)]), entries, sorted(chance.sample(range(1, bar + 20), 6)),
                       chance.choice([44100, 48000, 22050]), [(chance.randint(1, bar + 9), chance.randint(0, 999999)) for _ in range(4)]))


def line(rest, ample=4):
    return 'composition "x" { ample %d  tempo 120  %s  master-seed 1 }' % (ample, rest)


readings = [
    {'name': 'in the order of the song', 'song': line('tempo 90 at 33 over 4  tempo 140 at 17  meter 7/8 at 9'),
     'entries': ['meter 7/8 at 9', 'tempo 140 at 17', 'tempo 90 at 33 over 4'], 'codes': []},
    {'name': 'a beat as a number and as a fraction', 'song': line('tempo 90 at 3:2.5  tempo 100 at 5:7/3'),
     'entries': ['tempo 90 at 3:2.5', 'tempo 100 at 5:7/3'], 'codes': []},
    {'name': 'the block form', 'song': line('').replace('    ', '  ') + '\ntimeline {\n  tempo 140 at 17   # faster\n\n  meter 3/4 at 5\n}',
     'entries': ['meter 3/4 at 5', 'tempo 140 at 17'], 'codes': []},
    {'name': 'what bar 1 says already', 'song': line('tempo 120 at 1  meter 4/4 at 1'), 'entries': [], 'codes': []},
    {'name': 'another tempo at bar 1', 'song': line('tempo 130 at 1'), 'entries': [], 'codes': ['AMP7130']},
    {'name': 'a ramp from bar 1', 'song': line('tempo 130 at 1 over 4'), 'entries': ['tempo 130 at 1 over 4'], 'codes': []},
    {'name': 'twice at 5', 'song': line('tempo 90 at 5  tempo 100 at 5'), 'entries': ['tempo 90 at 5'], 'codes': ['AMP7130']},
    {'name': 'two meters at 5', 'song': line('meter 3/4 at 5  meter 5/4 at 5'), 'entries': ['meter 3/4 at 5'], 'codes': ['AMP7130']},
    {'name': 'bar 0', 'song': line('tempo 90 at 0'), 'entries': [], 'codes': ['AMP7130']},
    {'name': 'beat 5 of a bar of four', 'song': line('tempo 90 at 3:5'), 'entries': [], 'codes': ['AMP7130']},
    {'name': 'a meter inside a bar', 'song': line('meter 7/8 at 3:2'), 'entries': [], 'codes': ['AMP7130']},
    {'name': 'inside a ramp', 'song': line('tempo 90 at 3 over 4  tempo 100 at 5'), 'entries': ['tempo 90 at 3 over 4'], 'codes': ['AMP7130']},
    {'name': 'right after a ramp', 'song': line('tempo 90 at 3 over 4  tempo 100 at 7'), 'entries': ['tempo 90 at 3 over 4', 'tempo 100 at 7'], 'codes': []},
    {'name': 'a tempo out of range', 'song': line('tempo 999 at 3'), 'entries': [], 'codes': ['AMP1002']},
    {'name': 'a meter that is not allowed', 'song': line('meter 7/5 at 3'), 'entries': [], 'codes': ['AMP1120']},
    {'name': 'both forms', 'song': line('tempo 90 at 9') + '\ntimeline {\n  tempo 100 at 17\n}', 'entries': ['tempo 90 at 9'], 'codes': ['AMP7131']},
    {'name': 'a line that does not belong', 'song': line('').replace('    ', '  ') + '\ntimeline {\n  swing 50 at 17\n}', 'entries': [], 'codes': ['AMP7130']},
]

with open(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'cases.json'), 'w', newline='\n') as f:
    f.write('{\n  "comment": "Made by make_cases.py; do not edit by hand.",\n  "clocks": [\n    ')
    f.write(',\n    '.join(json.dumps(c) for c in clocks))
    f.write('\n  ],\n  "readings": [\n    ')
    f.write(',\n    '.join(json.dumps(c) for c in readings))
    f.write('\n  ]\n}\n')
