"""Produce original quiet mono UI cues using damped sines; no game recordings."""
from pathlib import Path
import math, struct, wave
here=Path(__file__).resolve().parent
sample_rate=24000
cues={
 "tap": (.086, .14, [(0,446,.68),(.005,659,.28)]),
 "startup": (.397, .185, [(0,262,.50),(.041,392,.45),(.090,523,.37)]),
 "confirm": (.242, .17, [(0,349,.57),(.029,523,.46),(.069,698,.26)])
}
def sound(t,d,components):
 value=0
 for start,hz,gain in components:
  q=t-start
  if q<0:continue
  rise=math.sin(min(q/.014,1)*math.pi/2)**2
  decay=math.exp(-q/(d*.31))
  value+=gain*rise*decay*(.90*math.sin(2*math.pi*hz*q)+.10*math.sin(2*math.pi*(hz*2.01)*q))
 tail=min(1.,(d-t)/.034)
 return value*(.5-.5*math.cos(math.pi*max(0.,tail)))
for name,(duration,peak,components) in cues.items():
 samples=[sound(i/sample_rate,duration,components) for i in range(round(duration*sample_rate))]
 maximum=max(map(abs,samples))
 with wave.open(str(here/(name+'.wav')),'wb') as wav:
  wav.setnchannels(1);wav.setsampwidth(2);wav.setframerate(sample_rate)
  wav.writeframes(b''.join(struct.pack('<h',round(x*(32767*peak/maximum))) for x in samples))
