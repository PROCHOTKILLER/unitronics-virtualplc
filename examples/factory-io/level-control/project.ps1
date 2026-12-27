New-SceneProject -Scene 'Level Control' -File 'Level Control.vlp'

Input 0 Start 'Start'
Input 1 Reset 'Reset'
Input 2 Stop 'Stop' 'normally closed'
Input 3 Scene 'FACTORY I/O (Running)'
Output 0 StartLight 'Start light'
Output 1 ResetLight 'Reset light'
Output 2 StopLight 'Stop light'
AnalogIn 0 Level 'Level meter'
AnalogIn 1 Flow 'Flow meter' -Note 'flow through the discharge valve'
AnalogIn 2 Knob 'Setpoint'
AnalogOut 0 FillValve 'Fill valve'
AnalogOut 1 Discharge 'Discharge valve'
AnalogOut 2 ShowTarget 'SP' 'percent' -Integer
AnalogOut 3 ShowActual 'PV' 'percent' -Integer

Word Target 'Setpoint [0.1 %]' -NoReset
Word Actual 'Actual value [0.1 %]' -NoReset
Word Deviation 'Setpoint - actual value [0.1 %]' -NoReset
Word GainNow 'Controller gain in use' -NoReset
Word TimeNow 'Integral time in use [s]' -NoReset
Word Part 'Proportional part [0.1 %]'
Word Remain 'Remainder of the integration'
Word StepSize 'Integration step [0.01 %]'
Word Taken 'Part of the remainder already used'
Word Integral 'Integral part [0.01 %]'
Word Valve 'Controller output [0.1 %]'
Word FlowFill 'Flow mode: fill valve [0.1 %]' -NoReset

Show 'Setpoint [%]' Target '999.9'
Show 'Actual [%]' Actual '999.9'
Show 'Output [%]' Valve '999.9'
Show 'Level [%]' Level '999.9'
Show 'Flow [%]' Flow '999.9'
Switch-Bit FlowMode 'MODE' $false 'LEVEL: the fill valve holds the level. FLOW: the discharge valve holds the flow.' -Off 'LEVEL' -On 'FLOW'
Setting DischargeSet 'Discharge [%]' 300 0 1000 '999.9' 'LEVEL mode: opening of the discharge valve.' -Main
Setting LevelGain 'Level gain' 8 1 30 -Note 'Percent of valve opening for one percent of deviation.'
Setting LevelTime 'Level Ti [s]' 20 5 300 -Note 'Integral time.'
Setting FlowGain 'Flow gain [0.1]' 3 1 20 -Note 'As above, in tenths.'
Setting FlowTime 'Flow Ti [s]' 1 1 300 -Note 'Integral time. The flow follows the valve at once, so it can be short.'
Setting MaxTarget 'Highest SP [%]' 900 100 950 '999.9' 'LEVEL mode: limit for the setpoint knob.'
Setting HighLimit 'Level alarm [%]' 970 500 1000 '999.9' 'The alarm closes the fill valve and opens the discharge valve.'

Bit LevelMode 'Mode: level control'
Bit Sample 'Sampling pulse 0.1 s'
Bit OutHigh 'Controller output at the upper limit'
Bit OutLow 'Controller output at the lower limit'
Bit Integrate 'Integration enabled in this sample'
Timer HighDelay 2 'Level above the alarm limit'

Sig 'Sampling pulse' '^Tenth' 'Sample'
Sig 'Mode: level control' '!FlowMode' 'LevelMode'
Sig 'Setpoint from the knob' 'On' 'Target = Knob'
Sig 'LEVEL: limit of the setpoint' 'LevelMode & Target>MaxTarget' 'Target = MaxTarget'
Sig 'LEVEL: actual value and controller parameters' 'LevelMode' 'Actual = Level; GainNow = LevelGain; TimeNow = LevelTime'
Sig 'FLOW: actual value and controller parameters' 'FlowMode' 'Actual = Flow; GainNow = FlowGain; TimeNow = FlowTime'

Sig 'Level above the alarm limit' 'Scene & Level>=HighLimit' 'HighDelay'
Alarm HighLevel 'LEVEL TOO HIGH' 'HighDelay'

# PI controller: output = gain * deviation + integral. The integral has a finer resolution, and its division remainder is kept,
# so small deviations are not lost. Products stay below 32767: 1000 * 30 for the level, 1000 * 20 for the flow.
Seq 'A change of the mode starts with an empty integral' '^FlowMode' 'Integral = 0; Remain = 0'
Seq 'A change of the mode starts with an empty integral' '^LevelMode' 'Integral = 0; Remain = 0'
Seq 'Controller: deviation' 'On' 'Deviation = Target - Actual'
Seq 'Controller: proportional part' 'On' 'Part = Deviation * GainNow'
Seq 'Controller: the flow gain is given in tenths' 'FlowMode' 'Part = Part / 10'
Seq 'Controller: integrate only while running and not further into a limit' 'Running & Sample & (!OutHigh | Deviation<0) & (!OutLow | Deviation>0)' 'Integrate'
Seq 'Controller: integration, sum with the remainder' 'Integrate' 'Remain = Remain + Part'
Seq 'Controller: integration step' 'Integrate' 'StepSize = Remain / TimeNow'
Seq 'Controller: used part of the remainder' 'Integrate' 'Taken = StepSize * TimeNow'
Seq 'Controller: new remainder' 'Integrate' 'Remain = Remain - Taken'
Seq 'Controller: integral part' 'Integrate' 'Integral = Integral + StepSize'
Seq 'Controller: integral part not below 0' 'Integral<0' 'Integral = 0'
Seq 'Controller: integral part not above 100 %' 'Integral>10000' 'Integral = 10000'
Seq 'Controller: integral part in 0.1 %' 'On' 'Valve = Integral / 10'
Seq 'Controller: sum of both parts' 'On' 'Valve = Valve + Part'
Seq 'Controller: output at the upper limit' 'Valve>=1000' 'OutHigh'
Seq 'Controller: output at the lower limit' 'Valve<=0' 'OutLow'
Seq 'Controller: output not above 100 %' 'OutHigh' 'Valve = 1000'
Seq 'Controller: output not below 0' 'OutLow' 'Valve = 0'
Seq 'Controller at rest: the display shows 0' '!Running' 'Valve = 0'

Bit FillOpen 'Manual: fill valve open'
Bit DrainOpen 'Manual: discharge valve open'
Drive FillOpen '' -Manual 'FILL' -Latched -Comment 'Manual: fill valve open'
Drive DrainOpen '' -Manual 'DISCHARGE' -Latched -Comment 'Manual: discharge valve open'
Act 'Both valves are closed by default' 'On' 'FillValve = 0; Discharge = 0'
Act 'LEVEL: controller on the fill valve, fixed discharge' 'Running & LevelMode' 'FillValve = Valve; Discharge = DischargeSet'
Act 'FLOW: controller on the discharge valve' 'Running & FlowMode' 'Discharge = Valve'
Act 'FLOW: the fill valve keeps some liquid in the tank (level below 60 %)' 'FlowMode' 'FlowFill = 600 - Level'
Act 'FLOW: 1 % below this level opens the fill valve by 10 %' 'FlowMode' 'FlowFill = FlowFill * 10'
Act 'FLOW: fill valve' 'Running & FlowMode' 'FillValve = FlowFill'
Act 'Manual: fill valve' 'FillOpen & Level<HighLimit' 'FillValve = 1000'
Act 'Manual: discharge valve' 'DrainOpen' 'Discharge = 1000'
Act 'Level alarm: the tank is drained, the fill valve stays closed' 'HighLevel & Scene' 'FillValve = 0; Discharge = 1000'
Act 'Display SP in percent' 'On' 'ShowTarget = Target / 10'
Act 'Display PV in percent' 'On' 'ShowActual = Actual / 10'

Describe 'Holds the level of a tank, or the flow out of it, with a PI controller written in ladder logic.' @(
    'The setpoint comes from the knob on the panel. The panel displays show setpoint and actual value in percent.'
    'LEVEL mode: the fill valve holds the level while the discharge valve is open by a fixed amount.'
    'FLOW mode: the discharge valve holds the flow, and the fill valve keeps the tank about half full.'
    'The controller runs every 0.1 s. It stops integrating when the valve is fully open or closed.'
    'STOP closes both valves. While stopped, the valves can be opened from the Manual screen.'
) @(
    'Gains and integral times on the Setup screen. The defaults are calculated for the tank data in the Factory I/O manual.'
) @(
    'level control: rise to the setpoint, change of the setpoint and of the discharge, small overshoot'
    'flow control and the change between the modes'
    'STOP, level alarm with draining, manual valves'
)
