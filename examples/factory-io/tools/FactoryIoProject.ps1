# Builds a VisiLogic project (.vlp), its README and a symbol map from a compact scene definition (project.ps1).
# The project file itself is written by the vlgen CLI; this library only produces the vlgen manifest.
#
# Condition syntax:  Name  !Name  ^Name (rising edge)  Word>=10  A & B  (A | B & C)
# Output syntax:     Bit  +Bit (set)  -Bit (reset)  ~Bit (toggle)  Word = 5  Word = A + B  Word++  Word--
#                    Word = lin(Source, x1, y1, x2, y2)      several outputs are separated by ;
$ErrorActionPreference = 'Stop'

# ------------------------------------------------------------------ project state
function New-SceneProject {
    param([string]$Scene, [string]$File, [string]$Unit = 'V350-35-R34', [string]$IoConfiguration, [int]$DriverScale = 100, [switch]$NoPanel,
        [switch]$KeepOnRestart)   # the steps survive a restart of the scene and of the controller; only RESET held for 3 s clears them
    $script:P = @{
        KeepOnRestart = [bool]$KeepOnRestart; Map = New-Object Collections.ArrayList; MapSize = 0; MapColumns = 0; MapCells = @()
        Scene = $Scene; File = $File; Unit = $Unit; IoConfiguration = $IoConfiguration; DriverScale = $DriverScale; Panel = -not $NoPanel
        Symbols = [ordered]@{}; Timers = [ordered]@{}
        Inputs = @(); Outputs = @(); AnalogIn = @(); AnalogOut = @()
        NextBit = 40; NextAlarm = 100; NextStep = 120; NextHmi = 200; NextWord = 40; NextSetting = 100; NextTimer = 1; NextHelper = 300
        Reset = @(); ResetWords = @(); PowerUp = @(); Counters = @(); Machines = [ordered]@{}; Alarms = @(); Settings = @()
        Switches = @(); MainCells = @(); Manual = @(); Commands = @()
        Signals = New-Object Collections.ArrayList; Alarm = New-Object Collections.ArrayList
        Sequence = New-Object Collections.ArrayList; Actions = New-Object Collections.ArrayList
        Docs = [ordered]@{ Summary = ''; Behaviour = @(); Commissioning = @(); Tests = @() }
        PermitExtra = ''; Hold = ''
    }
    foreach ($b in @(
            @('HmiMain', 1, 'HMI: screen Main'), @('HmiManual', 2, 'HMI: screen Manual'), @('HmiSetup', 3, 'HMI: screen Setup'), @('HmiIo', 4, 'HMI: screen I/O'),
            @('HmiClear', 5, 'HMI: clear counters'), @('HmiStart', 10, 'HMI: START'), @('HmiStop', 11, 'HMI: STOP'), @('HmiReset', 12, 'HMI: RESET'),
            @('Running', 30, 'Automatic operation running'), @('Permit', 31, 'Run permit (scene / STOP / E-STOP / AUTO)'), @('Fault', 32, 'Any alarm active'),
            @('Manual', 33, 'Manual mode active'), @('StartReq', 34, 'START request (panel or HMI)'), @('StopReq', 35, 'STOP request (panel or HMI)'),
            @('ResetReq', 36, 'RESET request (panel or HMI)'), @('SeqReset', 37, 'Sequence reset pulse'), @('Ready', 38, 'The program is running'))) {
        Add-Symbol $b[0] "MB $($b[1])" $b[2] 'bit'
    }
    Add-Symbol 'On' 'SB 1' 'Always on' 'system'
    Add-Symbol 'FirstScan' 'SB 2' 'First scan' 'system'
    Add-Symbol 'Second' 'SB 3' 'Clock 1 s' 'system'
    Add-Symbol 'Tenth' 'SB 7' 'Clock 100 ms' 'system'
}

function Add-Symbol([string]$Name, [string]$Address, [string]$Description, [string]$Kind) {
    if ($Name -notmatch '^[A-Za-z]\w*$') { throw "Invalid symbol name: $Name" }
    if ($P.Symbols.Contains($Name)) { throw "Symbol declared twice: $Name" }
    if ($Description.Length -gt 50 -or $Description -match ',') { throw "Description of $Name is too long or contains a comma: $Description" }
    $P.Symbols[$Name] = [pscustomobject]@{ Name = $Name; Address = $Address; Description = $Description; Kind = $Kind }
}

# ------------------------------------------------------------------ declarations
function Input([int]$Number, [string]$Name, [string]$Tag, [string]$Note = '') {
    Add-Symbol $Name "I $Number" $Tag 'input'
    $P.Inputs += [pscustomobject]@{ Number = $Number; Name = $Name; Tag = $Tag; Note = $Note }
    if ($Name -eq 'Estop') { Add-EmergencyStop }
}
# Every scene with an E-STOP button gets a latched alarm: releasing the button is not enough, the operator has to press RESET.
# The button is a normally closed contact, so the alarm is enabled only after the driver has sent the inputs of a started scene.
function Add-EmergencyStop {
    Timer SceneUp 0.5 'Scene has been running for 0.5 s'
    Sig 'The scene is running and its inputs are valid' 'Scene' 'SceneUp'
    Alarm EstopAlarm 'EMERGENCY STOP' 'SceneUp & !Estop'
}
function Output([int]$Number, [string]$Name, [string]$Tag, [string]$Note = '') {
    Add-Symbol $Name "O $Number" $Tag 'output'
    $P.Outputs += [pscustomobject]@{ Number = $Number; Name = $Name; Tag = $Tag; Note = $Note }
}
# Analog values are handled as 0..1000 (0.01 V) or, with -Integer, as the plain number of the scene.
function AnalogIn([int]$Number, [string]$Name, [string]$Tag, [switch]$Integer, [string]$Note = '') {
    Add-Symbol "${Name}Raw" "MI $(10 + $Number)" "AI raw: $Tag" 'word'
    Word $Name "$Tag$(if ($Integer) { '' } else { ' [0.01 V]' })" -NoReset
    $P.AnalogIn += [pscustomobject]@{ Number = $Number; Name = $Name; Tag = $Tag; Note = $Note; Integer = [bool]$Integer }
    if ($Integer) {
        Word "${Name}Tmp" "$Tag rounding" -NoReset
        Sig "$Tag`: raw value to scene number (rounded)" 'On' "${Name}Tmp = ${Name}Raw + 2"
        Sig "$Tag`: 4.095 counts per unit" 'On' "$Name = ${Name}Tmp / 4"
    }
    else { Sig "$Tag`: raw value to 0.01 V" 'On' "$Name = lin(${Name}Raw, 0, 0, 4095, 1000)" }
}
function AnalogOut([int]$Number, [string]$Name, [string]$Tag, [string]$Note = '', [switch]$Integer) {
    Add-Symbol "${Name}Raw" "MI $Number" "AO raw: $Tag" 'word'
    Word $Name "$Tag$(if ($Integer) { '' } else { ' [0.01 V]' })" -NoReset
    $P.AnalogOut += [pscustomobject]@{ Number = $Number; Name = $Name; Tag = $Tag; Note = $Note; Integer = [bool]$Integer }
}
function Bit([string]$Name, [string]$Description) { Add-Symbol $Name "MB $($P.NextBit)" $Description 'bit'; $P.NextBit++; if ($P.NextBit -gt 100) { throw 'Too many bits' } }
function Latch([string]$Name, [string]$Description, [switch]$Keep) { Bit $Name $Description; if (-not $Keep) { $P.Reset += $Name } }
function Word([string]$Name, [string]$Description, [int]$Initial = 0, [switch]$NoReset) {
    Add-Symbol $Name "MI $($P.NextWord)" $Description 'word'; $P.NextWord++
    if ($P.NextWord -gt 100) { throw 'Too many words' }
    if (-not $NoReset) { $P.ResetWords += , @($Name, $Initial) }
}
function Counter([string]$Name, [string]$Description) { Word $Name $Description -NoReset; $P.Counters += $Name }
function Timer([string]$Name, [double]$Seconds, [string]$Description) {
    Add-Symbol $Name "T $($P.NextTimer)" $Description 'timer'; $P.NextTimer++
    $P.Timers[$Name] = [int][Math]::Round($Seconds * 100)
}
# Operator parameter: retentive, limited to Min..Max; an empty memory gets the default value.
function Setting([string]$Name, [string]$Label, [int]$Default, [int]$Min, [int]$Max, [string]$Format = '', [string]$Note = '', [switch]$Main) {
    Add-Symbol $Name "MI $($P.NextSetting)" $Label 'setting'; $P.NextSetting++
    if (-not $Format) { $Format = '9' * "$Max".Length }
    $P.Settings += [pscustomobject]@{ Name = $Name; Label = $Label; Default = $Default; Min = $Min; Max = $Max; Format = $Format; Note = $Note }
    if ($Min -gt 0) { Sig "Setting $Label`: default value for an empty memory" "$Name<$Min" "$Name = $Default" }
    else { Sig "Setting $Label`: not below the minimum" "$Name<$Min" "$Name = $Min"; $P.PowerUp += "$Name = $Default" }
    Sig "Setting $Label`: not above the maximum" "$Name>$Max" "$Name = $Max"
    if ($Main) { $P.MainCells += @{ Type = 'number'; Label = $Label; Word = $Name; Format = $Format; Keypad = $true } }
}
function Switch-Bit([string]$Name, [string]$Label, [bool]$Default, [string]$Note = '', [string]$Off = 'OFF', [string]$On = 'ON') {
    Bit $Name $Label
    Add-Symbol "Hmi$Name" "MB $($P.NextHmi)" "HMI: toggle $Name" 'bit'; $P.NextHmi++
    $P.Switches += [pscustomobject]@{ Name = $Name; Label = $Label; Default = $Default; Note = $Note }
    $P.PowerUp += $(if ($Default) { "+$Name" } else { "-$Name" })
    Sig "HMI switch: $Label" "^Hmi$Name" "~$Name"
    $P.MainCells += @{ Type = 'switch'; Label = $Label; Bit = $Name; Button = "Hmi$Name"; Off = $Off; On = $On }
}
function Command([string]$Name, [string]$Label, [string]$Description, [switch]$OnManual) {
    Add-Symbol $Name "MB $($P.NextHmi)" $Description 'bit'; $P.NextHmi++
    if ($OnManual) { $P.Manual += @{ Label = $Label; Bit = $Name } } else { $P.MainCells += @{ Type = 'button'; Label = $Label; Bit = $Name } }
}
function Show([string]$Label, [string]$Word, [string]$Format = '99999') { $P.MainCells += @{ Type = 'number'; Label = $Label; Word = $Word; Format = $Format; Keypad = $false } }
function Lamp([string]$Bit, [string]$Off, [string]$On, [string]$Color = 'ButtonGreen') { $P.MainCells += @{ Type = 'lamp'; Bit = $Bit; Off = $Off; On = $On; Color = $Color } }

# Storage rack: one retentive bit per cell (Cell1..CellN, MB 400 and up) and a screen with the rack, reached from the Main screen.
# The rungs that write the cells belong to the section Map. The cells are cleared by the sequence reset.
function CellMap([int]$Count, [int]$Columns) {
    $P.MapSize = $Count; $P.MapColumns = $Columns
    Add-Symbol 'HmiMap' 'MB 6' 'HMI: screen Map' 'bit'
    foreach ($n in 1..$Count) { Add-Symbol "Cell$n" "MB $(399 + $n)" "Cell $n is occupied" 'cell' }
    foreach ($g in (Get-Groups @(1..$Count) 6)) { Map "Sequence reset: cells $($g[0])-$($g[-1]) empty" 'SeqReset' (($g | ForEach-Object { "-Cell$_" }) -join '; ') }
}
# The cells declared inside the block are placed on the map screen, below the rack.
function On-MapScreen([scriptblock]$Cells) {
    $before = @($P.MainCells)
    $P.MainCells = @()
    & $Cells
    $P.MapCells += $P.MainCells
    $P.MainCells = $before
}

function Alarm([string]$Name, [string]$Text, [string]$Condition, [string]$ResetIf = '') {
    Add-Symbol $Name "MB $($P.NextAlarm)" "Alarm: $Text" 'alarm'; $P.NextAlarm++
    $P.Alarms += [pscustomobject]@{ Name = $Name; Text = $Text }
    $acknowledge = if ($ResetIf) { "^ResetReq & $ResetIf" } else { '^ResetReq' }
    Alm "Acknowledge: $Text" $acknowledge "-$Name"
    Alm "Alarm: $Text" $Condition "+$Name"
}

# ------------------------------------------------------------------ expressions to vlgen elements
function Get-Address([string]$Name) {
    if ($P.Symbols.Contains($Name)) { return $P.Symbols[$Name].Address }
    throw "Unknown symbol: $Name"
}
function Get-Value([string]$Text) { if ($Text -match '^-?\d+$') { $Text } else { Get-Address $Text } }
function Split-Top([string]$Text, [char]$Separator) {
    $depth = 0; $part = New-Object Text.StringBuilder; $parts = @()
    foreach ($c in $Text.ToCharArray()) {
        if ($c -eq '(') { $depth++ } elseif ($c -eq ')') { $depth-- }
        if ($c -eq $Separator -and $depth -eq 0) { $parts += $part.ToString().Trim(); [void]$part.Clear() } else { [void]$part.Append($c) }
    }
    if ($depth) { throw "Unbalanced parentheses: $Text" }
    , @($parts + $part.ToString().Trim())
}
function ConvertTo-Element([string]$Term) {
    if ($Term -match '^(!|\^)?([A-Za-z]\w*)$') {
        $kind = switch ($Matches[1]) { '!' { 'nc' } '^' { 'rising' } default { 'no' } }
        $symbol = $Matches[2]
        if ($P.Symbols.Contains($symbol) -and $P.Symbols[$symbol].Address -match '^M[IL]') { throw "Word used as a contact: $Term" }
        return [ordered]@{ type = 'contact'; kind = $kind; operand = (Get-Address $symbol) }
    }
    if ($Term -match '^(\S+?)\s*(>=|<=|==|!=|>|<)\s*(\S+)$') {
        $kinds = @{ '>=' = 'ge'; '<=' = 'le'; '==' = 'eq'; '!=' = 'ne'; '>' = 'gt'; '<' = 'lt' }
        return [ordered]@{ type = 'compare'; kind = $kinds[$Matches[2]]; left = (Get-Value $Matches[1]); right = (Get-Value $Matches[3]) }
    }
    throw "Condition not understood: '$Term'"
}
function ConvertTo-Series([string]$Text) { foreach ($t in (Split-Top $Text '&')) { ConvertTo-Element $t } }
function ConvertTo-Parallel([string[]]$Branches) {
    [ordered]@{ type = 'parallel'; branches = @(foreach ($b in $Branches) { [ordered]@{ elements = @(ConvertTo-Series $b) } }) }
}
function ConvertTo-Condition([string]$Text) {
    foreach ($factor in (Split-Top $Text '&')) {
        if ($factor -match '^\((.*)\)$') {
            $branches = Split-Top $Matches[1] '|'
            if ($branches.Count -eq 1) { ConvertTo-Series $branches[0] } else { ConvertTo-Parallel $branches }
        }
        else { ConvertTo-Element $factor }
    }
}
function ConvertTo-Output([string]$Text) {
    if ($Text -match '^([+\-~])?([A-Za-z]\w*)$') {
        $sign = $Matches[1]; $name = $Matches[2]
        if ($P.Timers.Contains($name)) { return [ordered]@{ type = 'timer'; operand = (Get-Address $name) } }
        $kind = switch ($sign) { '+' { 'set' } '-' { 'reset' } '~' { 'toggle' } default { 'direct' } }
        return [ordered]@{ type = 'coil'; kind = $kind; operand = (Get-Address $name) }
    }
    if ($Text -match '^(\w+)(\+\+|--)$') { return [ordered]@{ type = $(if ($Matches[2] -eq '++') { 'inc' } else { 'dec' }); operand = (Get-Address $Matches[1]) } }
    if ($Text -match '^(\w+)\s*=\s*lin\((\w+),\s*(-?\d+),\s*(-?\d+),\s*(-?\d+),\s*(-?\d+)\)$') {
        $m = $Matches
        return [ordered]@{ type = 'linearize'; input = (Get-Address $m[2]); x1 = $m[3]; y1 = $m[4]; x2 = $m[5]; y2 = $m[6]; destination = (Get-Address $m[1]) }
    }
    if ($Text -match '^(\w+)\s*=\s*(\S+)\s+([-+*/%])\s+(\S+)$') {
        $m = $Matches; $kinds = @{ '+' = 'add'; '-' = 'sub'; '*' = 'mul'; '/' = 'div'; '%' = 'mod' }
        return [ordered]@{ type = 'math'; kind = $kinds[$m[3]]; left = (Get-Value $m[2]); right = (Get-Value $m[4]); destination = (Get-Address $m[1]) }
    }
    if ($Text -match '^(\w+)\s*=\s*(\S+)$') { return [ordered]@{ type = 'store'; source = (Get-Value $Matches[2]); destination = (Get-Address $Matches[1]) } }
    throw "Output not understood: '$Text'"
}
function New-Rung([string]$Comment, [string]$Condition, [string]$Outputs) {
    try {
        $elements = @(ConvertTo-Condition $Condition)
        $items = @(foreach ($o in (Split-Top $Outputs ';')) { if ($o) { ConvertTo-Output $o } })
    }
    catch { throw "$($_.Exception.Message)  [rung: $Comment | $Condition -> $Outputs]" }
    if ($items.Count -eq 1 -and $items[0].type -in 'coil', 'timer') { return [ordered]@{ comment = $Comment; elements = $elements; output = $items[0] } }
    [ordered]@{ comment = $Comment; elements = $elements; outputs = $items }
}
# Columns used by a condition: a contact takes 6, a comparison 13 and a parallel group as much as its widest branch.
function Measure-Condition([string]$Text) {
    $width = 0
    foreach ($factor in (Split-Top $Text '&')) {
        if ($factor -match '^\((.*)\)$') { $width += (Split-Top $Matches[1] '|' | ForEach-Object { Measure-Condition $_ } | Measure-Object -Maximum).Maximum }
        elseif ($factor -match '[<>=]') { $width += 13 } else { $width += 6 }
    }
    $width
}
function Add-Helper([string]$Comment, [string]$Condition, [Collections.ArrayList]$List) {
    $name = "Part$($P.NextHelper)"
    $text = "Part of: $($Comment -replace '[,;]', '')"
    Add-Symbol $name "MB $($P.NextHelper)" $text.Substring(0, [Math]::Min(50, $text.Length)) 'helper'; $P.NextHelper++
    [void]$List.Add(@("$Comment (part of the condition)", $Condition, $name))
    $name
}
# Moves the leading factors to helper bits until the rest fits into the limit.
function Reduce-Factors([string]$Comment, [string[]]$Factors, [int]$Limit, [Collections.ArrayList]$List) {
    while ((Measure-Condition ($Factors -join ' & ')) -gt $Limit) {
        $n = $Factors.Count
        while ($n -gt 1 -and (Measure-Condition ($Factors[0..($n - 1)] -join ' & ')) -gt 30) { $n-- }
        $helper = Add-Helper $Comment ($Factors[0..($n - 1)] -join ' & ') $List
        $Factors = @($helper) + @($Factors | Select-Object -Skip $n)
    }
    $Factors -join ' & '
}
# A condition that does not fit into one rung is computed in parts, in the rungs above.
function Expand-Rung([string]$Comment, [string]$Condition, [string]$Outputs) {
    $list = New-Object Collections.ArrayList
    $limit = if ($Outputs -match '^[+\-~]?[A-Za-z]\w*$') { 30 } else { 22 }
    try {
        $factors = @(foreach ($factor in (Split-Top $Condition '&')) {
                if ($factor -match '^\((.*)\)$' -and (Measure-Condition $factor) -gt $limit) {
                    "($(@(foreach ($b in (Split-Top $Matches[1] '|')) { Reduce-Factors $Comment (Split-Top $b '&') $limit $list }) -join ' | '))"
                }
                else { $factor }
            })
        $rest = Reduce-Factors $Comment $factors $limit $list
    }
    catch { throw "$($_.Exception.Message)  [rung: $Comment | $Condition]" }
    [void]$list.Add(@($Comment, $rest, $Outputs))
    foreach ($r in $list) { New-Rung $r[0] $r[1] $r[2] }
}
# Rungs of the four program sections; the text is translated when the project is saved, so symbols may be declared later.
function Sig([string]$Comment, [string]$Condition, [string]$Outputs) { [void]$P.Signals.Add(@($Comment, $Condition, $Outputs)) }
function Alm([string]$Comment, [string]$Condition, [string]$Outputs) { [void]$P.Alarm.Add(@($Comment, $Condition, $Outputs)) }
function Seq([string]$Comment, [string]$Condition, [string]$Outputs) { [void]$P.Sequence.Add(@($Comment, $Condition, $Outputs)) }
function Act([string]$Comment, [string]$Condition, [string]$Outputs) { [void]$P.Actions.Add(@($Comment, $Condition, $Outputs)) }
function Map([string]$Comment, [string]$Condition, [string]$Outputs) { [void]$P.Map.Add(@($Comment, $Condition, $Outputs)) }

# ------------------------------------------------------------------ step machines
# Steps: ordered list "number:text"; a text that starts with ~ marks a step that may wait without a time limit.
function Machine([string]$Name, [string]$Title, [string[]]$Steps) {
    Word $Name "$Title`: step"
    Word "${Name}Prev" "$Title`: step in the previous scan"
    Word "${Name}Time" "$Title`: time in the step [s]"
    Bit "${Name}Same" "$Title`: step not changed"
    $list = [ordered]@{}; $wait = @()
    foreach ($s in $Steps) {
        $number, $text = $s -split ':', 2
        if ($text.StartsWith('~')) { $text = $text.Substring(1); $wait += "$Name$number" }
        $list[$number] = $text
        Add-Symbol "$Name$number" "MB $($P.NextStep)" "$Title $number`: $text" 'step'; $P.NextStep++
        if ($P.NextStep -gt 200) { throw 'Too many steps' }
    }
    $P.Machines[$Name] = [pscustomobject]@{ Name = $Name; Title = $Title; Steps = $list }
    Seq "$Title`: step not changed since the previous scan" "$Name==${Name}Prev" "${Name}Same"
    Seq "$Title`: remember the step for the next scan" 'On' "${Name}Prev = $Name"
    foreach ($n in $list.Keys) { Seq "$Title`: decoder, step $n - $($list[$n])" "$Name==$n" "$Name$n" }
    if ($wait.Count -lt $list.Count) {
        $idle = @("!${Name}Same", '!Running') + $wait
        Alm "$Title`: step time restarts with each step, in a pause and in waiting steps" "($($idle -join ' | '))" "${Name}Time = 0"
        Alm "$Title`: step time, one count per second" '^Second & Running' "${Name}Time++"
        Alarm "${Name}Late" "$Title STEP TIME" "Running & ${Name}Time>=StepLimit"
        Alm "$Title`: acknowledging restarts the step time" '^ResetReq' "${Name}Time = 0"
    }
}
# One bit per step for its transitions: the step lasts at least one full scan and ends only while the operation runs.
function Add-StepEnd([string]$Machine, [int]$From) {
    $name = "$Machine${From}End"
    if ($P.Symbols.Contains($name)) { return }
    Add-Symbol $name "MB $($P.NextHelper)" "$($P.Machines[$Machine].Title) $From`: transitions enabled" 'helper'; $P.NextHelper++
    Seq "$($P.Machines[$Machine].Title) $From`: transitions enabled" "Running & $Machine$From & ${Machine}Same" $name
}
function Go([string]$Machine, [int]$From, [int]$To, [string]$Condition, [string]$Extra = '') {
    $m = $P.Machines[$Machine]
    if (-not $m.Steps.Contains("$From") -or -not $m.Steps.Contains("$To")) { throw "Unknown step: $Machine $From -> $To" }
    Add-StepEnd $Machine $From
    Seq "$($m.Title) $From -> $To`: $($m.Steps["$To"])" "$Machine${From}End & $Condition" ("$Machine = $To" + $(if ($Extra) { "; $Extra" }))
}
# Transition after a fixed time in the step (the time restarts after a pause).
function Go-After([string]$Machine, [int]$From, [int]$To, [double]$Seconds, [string]$Condition = '', [string]$Extra = '') {
    $timer = "$Machine${From}T"
    Timer $timer $Seconds "$Machine step $From`: $Seconds s".Replace(',', '.')
    Add-StepEnd $Machine $From
    Seq "$($P.Machines[$Machine].Title) step $From`: delay" ("$Machine${From}End" + $(if ($Condition) { " & $Condition" })) $timer
    Go $Machine $From $To $timer $Extra
}

# ------------------------------------------------------------------ outputs
# When: branches separated by | ; each one needs Running unless -Hold is given (the actuator keeps its position in a pause).
# An empty When makes an output that is moved only from the Manual screen.
# Manual: button text; -Latched makes the button a toggle. ManualIf: interlock in manual mode.
function Drive([string]$Name, [string]$When, [switch]$Hold, [string]$Manual = '', [switch]$Latched, [string]$ManualIf = '', [string]$Comment = '') {
    $branches = @(foreach ($b in (Split-Top $When '|')) { if (-not $b) { continue }; if ($Hold) { $b } else { "Running & $b" } })
    if ($Manual) {
        $button = "Hmi$Name"
        Add-Symbol $button "MB $($P.NextHmi)" "HMI manual: $Name" 'bit'; $P.NextHmi++
        if ($Latched) {
            Latch "Man$Name" "Manual: $Name on"
            Act "Manual: $Manual on / off" "Manual & ^$button" "~Man$Name"
            Act "Manual: $Manual off outside manual mode" '!Manual' "-Man$Name"
            $P.Manual += @{ Label = $Manual; Bit = $button; State = "Man$Name" }
            $button = "Man$Name"
        }
        else { $P.Manual += @{ Label = $Manual; Bit = $button } }
        $branches += "Manual & $button" + $(if ($ManualIf) { " & $ManualIf" })
    }
    $condition = if ($branches.Count -eq 1) { $branches[0] } else { "($($branches -join ' | '))" }
    if (-not $Comment) { $Comment = "Output: $($P.Symbols[$Name].Description)" }
    Act $Comment $condition $Name
}

# Scenes without a panel start by themselves when they go to Run mode; STOP and START on the HMI work as usual.
function Start-WithScene {
    Latch StartDone 'Automatic start done for this scene run' -Keep
    Switch-Bit AutoStart 'AUTO START' $true 'Start by itself 2 s after the scene goes to Run.'
    Seq 'Automatic start: once per scene run' '^Scene' '-StartDone'
    Seq 'Automatic start: delay' 'Scene & AutoStart & !StartDone' 'StartDelay'
    Timer StartDelay 2 'Delay of the automatic start'
    Seq 'Automatic start' 'StartDelay & Permit' '+StartDone; +Running'
    Seq 'A START by hand also ends the automatic start' 'Running' '+StartDone'
}
function Permit([string]$Condition) { $P.PermitExtra = $Condition }
function Describe([string]$Summary, [string[]]$Behaviour, [string[]]$Commissioning = @(), [string[]]$Tests = @()) {
    $P.Docs.Summary = $Summary; $P.Docs.Behaviour = $Behaviour; $P.Docs.Commissioning = $Commissioning; $P.Docs.Tests = $Tests
}

# ------------------------------------------------------------------ HMI
function New-Label([int]$X, [int]$Y, [int]$W, [int]$H, [string]$Text) { [ordered]@{ type = 'label'; x = $X; y = $Y; width = $W; height = $H; text = $Text } }
function New-Button([int]$X, [int]$Y, [int]$W, [int]$H, [string]$Text, [string]$Bit, [string]$Background = 'ButtonBlue') {
    if ($Text.Length * 8 + 4 -gt $W) { throw "Button text too long for $W px: $Text" }
    [ordered]@{ type = 'button'; x = $X; y = $Y; width = $W; height = $H; text = $Text; operand = [int]((Get-Address $Bit) -split ' ')[1]; color = 'White'; background = $Background }
}
function New-Number([int]$X, [int]$Y, [int]$W, [int]$H, [string]$Word, [string]$Format, [bool]$Keypad) {
    [ordered]@{ type = 'numeric'; x = $X; y = $Y; width = $W; height = $H; operandType = 'MI'; operand = [int]((Get-Address $Word) -split ' ')[1]; format = $Format; keypad = $Keypad }
}
function New-State([int]$X, [int]$Y, [int]$W, [int]$H, [string]$Bit, [string]$Off, [string]$On, [string]$OnColor = 'ButtonGreen', [string]$OffColor = 'Silver') {
    foreach ($t in $Off, $On) { if ($t.Length * 6 + 2 -gt $W) { throw "Text too long for $W px: $t" } }
    $type, $number = (Get-Address $Bit) -split ' '
    [ordered]@{ type = 'binarytext'; x = $X; y = $Y; width = $W; height = $H; operandType = $type; operand = [int]$number
        textOff = $Off; colorOff = $(if ($OffColor -eq 'Silver') { 'Black' } else { 'White' }); backgroundOff = $OffColor; textOn = $On; colorOn = 'White'; backgroundOn = $OnColor }
}
function New-Screen([string]$Name, [string]$Title, [object[]]$Elements, [bool]$Startup = $false) {
    $header = [ordered]@{ type = 'label'; x = 0; y = 0; width = 320; height = 22; text = $Title; color = 'White'; background = 'Black'; font = 'MediumBold' }
    # A screen has at most four jumps, so the button of the map takes the place of "Main" on the main screen itself.
    $first = if ($Startup -and $P.MapSize) { New-Button 4 213 75 25 'Map' 'HmiMap' } else { New-Button 4 213 75 25 'Main' 'HmiMain' }
    $menu = @($first, (New-Button 83 213 75 25 'Manual' 'HmiManual'), (New-Button 162 213 75 25 'Setup' 'HmiSetup'), (New-Button 241 213 75 25 'I/O' 'HmiIo'))
    $screen = [ordered]@{ name = $Name }
    if ($Startup) { $screen.startup = $true }
    $screen.elements = @($header) + @($Elements) + $menu
    $jumps = if ($Startup -and $P.MapSize) { @(@(6, 5), @(2, 2), @(3, 3), @(4, 4)) } else { @(@(1, 1), @(2, 2), @(3, 3), @(4, 4)) }
    $screen.jumps = @(foreach ($j in $jumps) { [ordered]@{ touch = $j[0]; target = $j[1] } })
    $screen
}
function New-Cell([hashtable]$Cell, [int]$X, [int]$Y) {
    switch ($Cell.Type) {
        'number' {
            if ($Cell.Label.Length * 6 + 2 -gt 104) { throw "Label too long: $($Cell.Label)" }
            New-Label $X ($Y + 1) 104 20 $Cell.Label; New-Number ($X + 106) $Y 46 21 $Cell.Word $Cell.Format $Cell.Keypad
        }
        'switch' { New-Button $X $Y 98 21 $Cell.Label $Cell.Button; New-State ($X + 100) $Y 52 21 $Cell.Bit $Cell.Off $Cell.On }
        'button' { New-Button $X $Y 152 21 $Cell.Label $Cell.Bit }
        'lamp' { New-State $X $Y 152 21 $Cell.Bit $Cell.Off $Cell.On $Cell.Color }
    }
}
function New-Displays {
    $perScreen = 10
    $main = @(
        (New-State 4 26 152 21 'Running' 'STOPPED' 'RUNNING'), (New-State 162 26 152 21 'Fault' 'NO ALARM' 'ALARM: PRESS RESET' 'Red')
        (New-State 4 49 152 21 'Scene' 'SCENE: NOT RUNNING' 'SCENE: RUN' 'ButtonGreen' 'Red')
        $(if ($P.Panel -and $P.Symbols.Contains('Auto')) { New-State 162 49 152 21 'Auto' 'MODE: MANUAL' 'MODE: AUTO' } else { New-State 162 49 152 21 'Manual' 'MODE: AUTO' 'MODE: MANUAL' 'ButtonBlue' })
        (New-Button 4 187 100 24 'START' 'HmiStart' 'ButtonGreen'), (New-Button 109 187 100 24 'STOP' 'HmiStop' 'ButtonRed'), (New-Button 214 187 100 24 'RESET' 'HmiReset'))
    $cells = @($P.MainCells)
    for ($i = 0; $i -lt [Math]::Min($cells.Count, $perScreen); $i++) { $main += New-Cell $cells[$i] (4 + 158 * ($i % 2)) (72 + 23 * [Math]::Floor($i / 2)) }

    $manual = @((New-State 4 25 152 18 'Manual' 'MANUAL: LOCKED' 'MANUAL: ACTIVE'))
    if ($P.Manual.Count -gt 21) { throw 'Too many manual buttons' }
    for ($i = 0; $i -lt $P.Manual.Count; $i++) {
        $m = $P.Manual[$i]; $x = 4 + 105 * ($i % 3); $y = 46 + 23 * [Math]::Floor($i / 3)
        if ($m.State) { $manual += New-Button $x $y 88 21 $m.Label $m.Bit; $manual += New-State ($x + 89) $y 14 21 $m.State '-' '1' }
        else { $manual += New-Button $x $y 103 21 $m.Label $m.Bit }
    }

    # Setup: alarms on top, then the settings and the cells that did not fit on the main screen.
    $setup = @(); $i = 0
    foreach ($a in $P.Alarms) { $setup += New-State (4 + 158 * ($i % 2)) (25 + 19 * [Math]::Floor($i / 2)) 152 17 $a.Name $a.Text $a.Text 'Red'; $i++ }
    $onMain = @(@($cells | Select-Object -First $perScreen) + @($P.MapCells) | Where-Object { $_.Type -eq 'number' } | ForEach-Object { $_.Word })
    $rest = @($cells | Select-Object -Skip $perScreen)
    $rest += @($P.Settings | Where-Object { $_.Name -notin $onMain -and $_.Name -notin @($rest | ForEach-Object { $_.Word }) } | ForEach-Object { @{ Type = 'number'; Label = $_.Label; Word = $_.Name; Format = $_.Format; Keypad = $true } })
    if ($P.Counters.Count) { $rest += @{ Type = 'button'; Label = 'CLEAR COUNTERS'; Bit = 'HmiClear' } }
    $top = 27 + 19 * [Math]::Ceiling($P.Alarms.Count / 2)
    if ($top + 23 * [Math]::Ceiling($rest.Count / 2) -gt 212) { throw "Setup screen is full: $($P.Alarms.Count) alarms, $($rest.Count) cells" }
    for ($i = 0; $i -lt $rest.Count; $i++) { $setup += New-Cell $rest[$i] (4 + 158 * ($i % 2)) ($top + 23 * [Math]::Floor($i / 2)) }

    # I/O: names while they fit, otherwise addresses only.
    $points = @($P.Inputs | ForEach-Object { @{ Bit = $_.Name; Text = "I$($_.Number) $($_.Name)"; Short = "I$($_.Number)" } }) +
        @($P.Outputs | ForEach-Object { @{ Bit = $_.Name; Text = "O$($_.Number) $($_.Name)"; Short = "O$($_.Number)" } })
    $io = @(); $i = 0
    foreach ($q in $points) {
        if ($points.Count -le 36) { $io += New-State (4 + 105 * [Math]::Floor($i / 12)) (25 + 15 * ($i % 12)) 104 14 $q.Bit $q.Text $q.Text }
        else { $io += New-State (4 + 31 * ($i % 10)) (25 + 30 * [Math]::Floor($i / 10)) 30 28 $q.Bit $q.Short $q.Short }
        $i++
    }
    $displays = @((New-Screen 'S1_MAIN' $P.Scene.ToUpperInvariant() $main $true), (New-Screen 'S2_MANUAL' 'MANUAL CONTROL' $manual),
        (New-Screen 'S3_SETUP' 'ALARMS AND SETTINGS' $setup), (New-Screen 'S4_IO' 'INPUTS AND OUTPUTS' $io))
    if ($P.MapSize) { $displays += New-Screen 'S5_MAP' 'RACK (GREEN = OCCUPIED)' (New-MapElements) }
    [ordered]@{ definition = [ordered]@{ screen = '320x240'; displays = $displays } }
}
# The rack as seen in the scene: cell 1 at the bottom left, one row of the screen per level.
function New-MapElements {
    $columns = $P.MapColumns; $rows = [int][Math]::Ceiling($P.MapSize / $columns); $step = [int][Math]::Floor(315 / $columns)
    foreach ($n in 1..$P.MapSize) {
        $row = [int][Math]::Floor(($n - 1) / $columns)
        New-State (4 + $step * (($n - 1) % $columns)) (26 + 20 * ($rows - 1 - $row)) ($step - 2) 18 "Cell$n" "$n" "$n"
    }
    $top = 29 + 20 * $rows
    if ($top + 23 * [Math]::Ceiling($P.MapCells.Count / 2) -gt 212) { throw 'Map screen is full' }
    for ($i = 0; $i -lt $P.MapCells.Count; $i++) { New-Cell $P.MapCells[$i] (4 + 158 * ($i % 2)) ($top + 23 * [Math]::Floor($i / 2)) }
}

# ------------------------------------------------------------------ program frame
# Called after all declarations: common rungs of every project.
function Complete-Frame {
    $estop = $P.Symbols.Contains('Estop'); $auto = $P.Symbols.Contains('Auto')
    $frameSignals = @(
        @('START request', $(if ($P.Panel) { '(Start | HmiStart)' } else { 'HmiStart' }), 'StartReq'),
        @('STOP request; the STOP button is a normally closed contact', $(if ($P.Panel) { '(!Stop | HmiStop)' } else { 'HmiStop' }), 'StopReq'),
        @('RESET request', $(if ($P.Panel) { '(Reset | HmiReset)' } else { 'HmiReset' }), 'ResetReq'))
    $P.Signals.InsertRange(0, $frameSignals)

    $after = New-Object Collections.ArrayList
    if ($P.Alarms.Count) {
        $names = @($P.Alarms | ForEach-Object { $_.Name })
        [void]$after.Add(@('Any alarm active', $(if ($names.Count -eq 1) { $names[0] } else { "($($names -join ' | '))" }), 'Fault'))
    }
    $permit = @('Scene') + $(if ($auto) { 'Auto' }) + $(if ($estop) { 'Estop' }) + '!StopReq' + '!Fault' + $(if ($P.PermitExtra) { $P.PermitExtra })
    [void]$after.Add(@('Run permit', ($permit -join ' & '), 'Permit'))
    [void]$after.Add(@('START begins or resumes automatic operation', '^StartReq & Permit', '+Running'))
    [void]$after.Add(@('STOP, an alarm or a missing permit pauses the sequence; the steps are kept', '!Permit', '-Running'))
    $manual = @('Scene') + $(if ($auto) { '!Auto' } else { '!Running' }) + $(if ($estop) { 'Estop'; '!EstopAlarm' })
    [void]$after.Add(@('Manual mode', ($manual -join ' & '), 'Manual'))
    Timer 'ResetHeld' 3 'RESET held for 3 s'
    [void]$after.Add(@('RESET held for 3 s while the operation is stopped', 'ResetReq & !Running', 'ResetHeld'))
    if ($P.KeepOnRestart) { [void]$after.Add(@('Sequence reset: RESET held', 'ResetHeld', 'SeqReset')) }
    else { [void]$after.Add(@('Sequence reset: scene started again or RESET held', '(^Scene | ResetHeld)', 'SeqReset')) }
    if ($P.Counters.Count) {
        $outputs = ($P.Counters | ForEach-Object { "$_ = 0" }) -join '; '
        [void]$after.Add(@('Clear the counters (button on the Setup screen)', '^HmiClear', $outputs))
    }
    $P.Alarm.AddRange($after)

    Act 'The program is running' 'On' 'Ready'
    if ($P.Panel) {
        Act 'Start light: running' 'Running' 'StartLight'
        Act 'Reset light flashes while an alarm waits for RESET' 'Fault & Second' 'ResetLight'
        Act 'Stop light: stopped' '!Running' 'StopLight'
    }
    foreach ($a in $P.AnalogOut) {
        Act "$($a.Tag): not below 0" "$($a.Name)<0" "$($a.Name) = 0"
        Act "$($a.Tag): not above full scale" "$($a.Name)>1000" "$($a.Name) = 1000"
        Act "$($a.Tag): analog output 0-10 V" 'On' "$($a.Name)Raw = lin($($a.Name), 0, 0, 1000, 4095)"
    }
}
function Get-Groups([object[]]$Items, [int]$Size) { for ($i = 0; $i -lt $Items.Count; $i += $Size) { , @($Items[$i..([Math]::Min($i + $Size, $Items.Count) - 1)]) } }

# ------------------------------------------------------------------ manifest
function New-Manifest {
    Complete-Frame
    $reset = New-Object Collections.ArrayList
    # The subroutine runs in the first scan and with SeqReset; with -KeepOnRestart the first scan only stops the operation.
    $when = if ($P.KeepOnRestart) { 'SeqReset' } else { 'On' }
    $latched = @($P.Reset)
    if ($P.KeepOnRestart) { [void]$reset.Add((New-Rung 'Power-up and sequence reset: operation stopped' 'On' '-Running')) } else { $latched = @('Running') + $latched }
    foreach ($g in (Get-Groups $latched 6)) { [void]$reset.Add((New-Rung 'Sequence reset: latched bits off' $when (($g | ForEach-Object { "-$_" }) -join '; '))) }
    foreach ($g in (Get-Groups @($P.ResetWords | ForEach-Object { "$($_[0]) = $($_[1])" }) 6)) { [void]$reset.Add((New-Rung 'Sequence reset: steps and working values' $when ($g -join '; '))) }
    if ($P.PowerUp.Count) { foreach ($g in (Get-Groups $P.PowerUp 6)) { [void]$reset.Add((New-Rung 'Power-up: switches and settings to their defaults' 'FirstScan' ($g -join '; '))) } }

    $bodies = [ordered]@{
        '01_RESET'    = @($reset)
        '02_SIGNALS'  = @($P.Signals | ForEach-Object { Expand-Rung $_[0] $_[1] $_[2] })
        '03_ALARMS'   = @($P.Alarm | ForEach-Object { Expand-Rung $_[0] $_[1] $_[2] })
        '04_SEQUENCE' = @($P.Sequence | ForEach-Object { Expand-Rung $_[0] $_[1] $_[2] })
        '05_OUTPUTS'  = @($P.Actions | ForEach-Object { Expand-Rung $_[0] $_[1] $_[2] })
        '06_CELL_MAP' = @($P.Map | ForEach-Object { Expand-Rung $_[0] $_[1] $_[2] })
    }
    $written = @{}
    $subroutines = foreach ($name in @($bodies.Keys)) {
        if (-not $bodies[$name].Count) { $bodies.Remove($name); continue }
        $timers = @()
        foreach ($rung in $bodies[$name]) {
            foreach ($o in @($(if ($rung.Contains('output')) { $rung.output } else { $rung.outputs }))) {
                if ($o.type -eq 'timer') { $timers += $o.operand }
                if ($o.type -eq 'timer' -or ($o.type -eq 'coil' -and $o.kind -eq 'direct')) {
                    if ($written[$o.operand]) { throw "Double coil: $($o.operand) in '$($rung.comment)' and '$($written[$o.operand])'" }
                    $written[$o.operand] = $rung.comment
                }
            }
        }
        $definition = [ordered]@{ name = $name }
        if ($timers.Count) {
            $definition.operands = @($P.Timers.Keys | Where-Object { (Get-Address $_) -in $timers } | ForEach-Object {
                    [ordered]@{ address = (Get-Address $_); description = $P.Symbols[$_].Description; preset = $P.Timers[$_] } })
        }
        $definition.rungs = $bodies[$name]
        [ordered]@{ definition = $definition }
    }
    foreach ($t in $P.Timers.Keys) { if (-not $written[(Get-Address $t)]) { throw "Timer without a coil: $t" } }

    $main = foreach ($name in $bodies.Keys) {
        $condition = if ($name -eq '01_RESET') { [ordered]@{ type = 'parallel'; branches = @(
                    [ordered]@{ elements = @([ordered]@{ type = 'contact'; kind = 'no'; operand = 'SB 2' }) }, [ordered]@{ elements = @([ordered]@{ type = 'contact'; kind = 'no'; operand = 'MB 37' }) }) } }
        else { [ordered]@{ type = 'contact'; kind = 'no'; operand = 'SB 1' } }
        [ordered]@{ comment = "Call $name"; elements = @($condition); outputs = @([ordered]@{ type = 'call'; name = $name }) }
    }

    $hardware = [ordered]@{}
    if ($P.IoConfiguration) { $hardware.ioConfiguration = $P.IoConfiguration }
    $modules = @(); $links = @(); $position = 1
    if ($P.AnalogIn.Count) {
        $modules += [ordered]@{ position = $position; model = 'IO-AI4-AO2' }
        foreach ($a in $P.AnalogIn) { $links += [ordered]@{ position = $position; ioGeneralIndex = $a.Number + 1; mode = '0-10V'; operands = @("MI $(10 + $a.Number)") } }
        $position++
    }
    if ($P.AnalogOut.Count) {
        $modules += [ordered]@{ position = $position; model = 'IO-AO6X' }
        foreach ($a in $P.AnalogOut) { $links += [ordered]@{ position = $position; ioGeneralIndex = $a.Number + 1; mode = '0-10V'; operands = @("MI $($a.Number)") } }
    }
    if ($modules.Count) { $hardware.modules = $modules; $hardware.memoryLinked = $links }

    $manifest = [ordered]@{ operands = @($P.Symbols.Values | Where-Object { $_.Kind -notin 'system', 'timer' } | ForEach-Object { [ordered]@{ address = $_.Address; description = $_.Description } }) }
    if ($hardware.Count) { $manifest.hardware = $hardware }
    $manifest.subroutines = @($subroutines)
    $manifest.append = @([ordered]@{ subroutine = '! Main Routine'; rungs = @($main) })
    $manifest.displays = New-Displays
    $P.RungCount = ($bodies.Values | ForEach-Object { $_.Count } | Measure-Object -Sum).Sum
    $manifest
}

# ------------------------------------------------------------------ README of the example
function New-Readme {
    $t = New-Object Collections.ArrayList
    function Line([string]$Text = '') { [void]$t.Add($Text) }
    $hardware = switch ($P.Unit) { 'V-570' { "V570 with snap-in $($P.IoConfiguration)" } default { if ($P.IoConfiguration) { $P.IoConfiguration } else { $P.Unit } } }
    if ($P.AnalogIn.Count) { $hardware += ' + IO-AI4-AO2' }
    if ($P.AnalogOut.Count) { $hardware += ' + IO-AO6X' }
    Line "# $($P.Scene)"; Line; Line $P.Docs.Summary; Line
    Line "| | |"; Line '| :--- | :--- |'
    Line "| Project | [``$($P.File)``](<$($P.File)>) |"
    Line "| Controller | $hardware |"
    Line "| Factory I/O scene | $($P.Scene) |"
    Line "| Driver | Modbus TCP/IP Client, ``127.0.0.1:502``, all offsets 0, **scale $($P.DriverScale)** |"
    if ($P.DriverScale -ne 100) { Line "| |  |" }
    Line; Line "Start-up of virtualplc and of the driver is described in the [list of examples](../README.md)."
    if ($P.AnalogIn.Count + $P.AnalogOut.Count -and $P.Docs.Scale) { Line; Line "> **Set the driver scale to 100.** $($P.Docs.Scale)" }
    Line; Line '## How it works'; foreach ($b in $P.Docs.Behaviour) { Line "- $b" }
    if ($P.Machines.Count) {
        Line; Line '| Sequence | Steps |'; Line '| :--- | :--- |'
        foreach ($m in $P.Machines.Values) { Line "| $($m.Title) (``$(Get-Address $m.Name)``) | $((@($m.Steps.Keys | ForEach-Object { "$_ $($m.Steps[$_])" })) -join ', ') |" }
    }
    if ($P.Docs.Commissioning.Count) { Line; Line '## Check or set in the real scene'; foreach ($b in $P.Docs.Commissioning) { Line "- $b" } }
    Line; Line '## Operation'
    if ($P.Panel) { Line '- START, STOP and RESET work from the panel of the scene and from the HMI.' }
    else { Line '- The scene has no START button. Use START, STOP and RESET on the HMI.' }
    Line '- STOP pauses the sequence. START continues from the same step.'
    if ($P.Alarms.Count) { Line "- An alarm pauses the sequence as well$(if ($P.Panel) { ' and the Reset light flashes' }): remove the cause, press RESET, then START." }
    if ($P.Symbols.Contains('Estop')) { Line '- The E-STOP is an alarm: release the button, press RESET, then START.' }
    if ($P.KeepOnRestart) {
        Line '- RESET acknowledges alarms. RESET held for 3 s while stopped resets the sequence and empties the map of the rack.'
        Line '- The sequence and the map are kept when the scene or the controller is restarted. **After the scene was in Edit mode, hold RESET for 3 s**, as Factory I/O then starts with empty racks.'
    }
    else { Line '- RESET acknowledges alarms. RESET held for 3 s while stopped resets the sequence. It is also reset when the scene goes from Edit to Run.' }
    if ($P.MapSize) { Line "- The button ``Map`` on the Main screen opens the rack: one field per cell, ``MB 400`` = cell 1 up to ``MB $(399 + $P.MapSize)`` = cell $($P.MapSize)." }
    if ($P.Symbols.Contains('Auto')) { Line '- With the selector outside AUTO, the actuators can be moved from the Manual screen. Hold RESET first when the sequence was interrupted, otherwise clamps and grippers keep their state.' }
    elseif ($P.Manual.Count) { Line '- While the operation is stopped, the actuators can be moved from the Manual screen.' }
    if ($P.Settings.Count) {
        Line; Line '| Setting | Operand | Default | Range | |'; Line '| :--- | :--- | ---: | :--- | :--- |'
        foreach ($s in $P.Settings) { Line "| $($s.Label) | ``$(Get-Address $s.Name)`` | $($s.Default) | $($s.Min)-$($s.Max) | $($s.Note) |" }
    }
    if ($P.Switches.Count) {
        Line; Line '| Switch | Operand | Default | |'; Line '| :--- | :--- | :--- | :--- |'
        foreach ($s in $P.Switches) { Line "| $($s.Label) | ``$(Get-Address $s.Name)`` | $(if ($s.Default) { 'on' } else { 'off' }) | $($s.Note) |" }
    }
    Line; Line '## I/O map'; Line; Line '| Controller | Factory I/O tag | Modbus | |'; Line '| :--- | :--- | :--- | :--- |'
    foreach ($i in $P.Inputs) { Line "| ``I $($i.Number)`` | $($i.Tag) | Coil $($i.Number) | $($i.Note) |" }
    foreach ($o in $P.Outputs) { Line "| ``O $($o.Number)`` | $($o.Tag) | Input $($o.Number) | $($o.Note) |" }
    foreach ($a in $P.AnalogIn) { Line "| ``MI $(10 + $a.Number)`` (AI $($a.Number)) | $($a.Tag) | Holding Reg $($a.Number) | $($a.Note) |" }
    foreach ($a in $P.AnalogOut) { Line "| ``MI $($a.Number)`` (AO $($a.Number)) | $($a.Tag) | Input Reg $($a.Number) | $($a.Note) |" }
    if ($P.Alarms.Count) { Line; Line '## Alarms'; Line; Line '| Text on the HMI | Operand |'; Line '| :--- | :--- |'; foreach ($a in $P.Alarms) { Line "| $($a.Text) | ``$(Get-Address $a.Name)`` |" } }
    if ($P.Docs.Tests.Count) { Line; Line '## Tested'; Line 'Run in virtualplc against a simplified model of the scene ([`test.ps1`](test.ps1)), not in Factory I/O itself:'; foreach ($b in $P.Docs.Tests) { Line "- $b" } }
    ($t -join "`r`n") + "`r`n"
}

function Save-SceneProject([string]$Directory, [string]$Vlgen, [string]$WorkDirectory) {
    $utf8 = New-Object Text.UTF8Encoding($false)
    $manifest = New-Manifest
    $manifestFile = Join-Path $WorkDirectory ([IO.Path]::ChangeExtension($P.File, '.manifest.json'))
    [IO.File]::WriteAllText($manifestFile, ($manifest | ConvertTo-Json -Depth 20), $utf8)
    $symbols = [ordered]@{}
    foreach ($s in $P.Symbols.Values) { $symbols[$s.Name] = $s.Address }
    [IO.File]::WriteAllText((Join-Path $WorkDirectory ([IO.Path]::ChangeExtension($P.File, '.symbols.json'))), ($symbols | ConvertTo-Json), $utf8)
    $target = Join-Path $Directory $P.File
    $built = Join-Path $WorkDirectory $P.File
    if (Test-Path -LiteralPath $built) { Remove-Item -LiteralPath $built -Confirm:$false }
    $ErrorActionPreference = 'Continue'   # vlgen writes its errors to the error stream
    $log = & $Vlgen project --manifest $manifestFile --new $P.Unit --output $built --lang en 2>&1
    if ($LASTEXITCODE) { throw "vlgen project failed ($LASTEXITCODE):`n$($log -join "`n")" }
    $check = & $Vlgen verify project --file $built --lang en
    if ($LASTEXITCODE) { throw "vlgen verify failed ($LASTEXITCODE):`n$($check -join "`n")" }
    Copy-Item -LiteralPath $built -Destination $target -Force
    [IO.File]::WriteAllText((Join-Path $Directory 'README.md'), (New-Readme), $utf8)
    # PRJ011 (written in more than one place) is normal for set/reset bits and step words; New-Manifest rejects real double coils.
    $all = @(@($log) + @($check) | Where-Object { $_ -match '^\[(WARN|ERROR)' } | Select-Object -Unique)
    $warnings = @($all | Where-Object { $_ -notmatch 'PRJ011' })
    "$($P.Scene): $($P.RungCount) rungs, $($P.Symbols.Count) symbols, $([Math]::Round((Get-Item -LiteralPath $target).Length / 1KB)) KB, warnings: $($warnings.Count) (+ $($all.Count - $warnings.Count) x PRJ011)"
    $warnings
}
