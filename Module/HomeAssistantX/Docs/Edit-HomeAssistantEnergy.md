---
external help file: HomeAssistantX-help.xml
Module Name: HomeAssistantX
online version: https://github.com/EvotecIT/HomeAssistantX
schema: 2.0.0
---
# Edit-HomeAssistantEnergy
## SYNOPSIS
Previews or applies scoped source and device changes to the Energy dashboard.

## SYNTAX
### __AllParameterSets
```powershell
Edit-HomeAssistantEnergy -EditJson <string> [-ExpectedRevision <string>] [-Connection <HomeAssistantConnection>] [-WhatIf] [-Confirm] [<CommonParameters>]
```

## DESCRIPTION
Previews or applies scoped source and device changes to the Energy dashboard.

## EXAMPLES

### EXAMPLE 1
```powershell
Edit-HomeAssistantEnergy -EditJson '{"devices":[{"statisticId":"sensor.outlet_energy","powerEntityId":"sensor.outlet_power","upstreamStatisticId":"sensor.circuit_energy"}]}'
```


## PARAMETERS

### -Connection
Optional explicit session returned by Connect-HomeAssistant. It also accepts pipeline input.

```yaml
Type: HomeAssistantConnection
Parameter Sets: __AllParameterSets
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: True (ByValue)
Accept wildcard characters: False
```

### -EditJson
An Energy source edit, device edit, or device removal in JSON. Omit the revision to preview.

```yaml
Type: String
Parameter Sets: __AllParameterSets
Aliases: None
Possible values:

Required: True
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### -ExpectedRevision
The revision returned by preview. Supply it to apply the same edit.

```yaml
Type: String
Parameter Sets: __AllParameterSets
Aliases: None
Possible values:

Required: False
Position: named
Default value: None
Accept pipeline input: False
Accept wildcard characters: False
```

### CommonParameters
This cmdlet supports the common parameters: -Debug, -ErrorAction, -ErrorVariable, -InformationAction, -InformationVariable, -OutVariable, -OutBuffer, -PipelineVariable, -Verbose, -WarningAction, and -WarningVariable. For more information, see [about_CommonParameters](http://go.microsoft.com/fwlink/?LinkID=113216).

## INPUTS

- `HomeAssistantX.PowerShell.HomeAssistantConnection`: An explicit, disposable Home Assistant session passed between cmdlets.

## OUTPUTS

- `HomeAssistantX.Energy.HomeAssistantEnergyEditPreview`
- `HomeAssistantX.Energy.HomeAssistantEnergyEditResult`

## RELATED LINKS

- None
