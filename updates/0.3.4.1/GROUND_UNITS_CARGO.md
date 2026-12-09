# Carga de veículos do Jp.T Ground Units Pack

O provedor usa o ID BepInEx `jpt.groundunits.cargoprofiles`. Ele registra montagens individuais dos veículos do pack no catálogo de armamentos do Nuclear Option. Consulte as montagens depois do carregamento do catálogo.

| Opção | Chave no catálogo |
| --- | --- |
| `[Parachute]` | `jp_ground_units_cargo_<jsonKey do veículo em minúsculas invariantes>` |
| `[RK]` | `JP_RDK_jp_ground_units_cargo_<jsonKey do veículo em minúsculas invariantes>` |

Para o RGM-98, por exemplo, as chaves são `jp_ground_units_cargo_jp_afv8_rgm98` e `JP_RDK_jp_ground_units_cargo_jp_afv8_rgm98`. Cada montagem contém uma unidade e o campo `MountedCargo.cargo` devolve a definição original. Os dois perfis vêm dessa definição. A aeronave aplica seus limites de encaixe, decide os pontos de apoio e executa a soltura.

A opção de paraquedas usa o sistema nativo do jogo. A outra é registrada pelo runtime Type-12 0.5.0 incluso no pacote. O provedor consegue registrar as montagens de paraquedas quando o runtime Type-12 estiver ausente. O Courier usa a mesma DLL Type-12 quando ambos os mods estão disponíveis.

## Dependência opcional

Este exemplo em C# consulta o sprite pelo ID original do veículo, inclusive quando a carga tem retrojatos. A consulta retorna `null` quando a extensão ou o perfil estiver ausente. A aeronave pode usar seu sprite de reserva nesse caso.

```csharp
using BepInEx.Bootstrap;
using UnityEngine;

static Sprite GroundUnitsCargoIcon(MountedCargo load)
{
    if (load == null || !load.cargo ||
        !Chainloader.PluginInfos.TryGetValue("jpt.groundunits.cargoprofiles", out var plugin) ||
        !plugin.Instance)
        return null;

    var api = plugin.Instance.GetType().Assembly.GetType("Japensou.NuclearOption.GroundUnits.CargoProfiles");
    var lookup = api?.GetMethod("TryGetSprite");
    var args = new object[] { load.cargo.jsonKey, null };
    return lookup != null && (bool)lookup.Invoke(null, args) ? (Sprite)args[1] : null;
}
```

Aplique o sprite à cópia local de `WeaponInfo` do seletor da aeronave. O provedor mantém o sprite e a textura compartilhados. Faça a consulta na thread principal da Unity e trate o sprite como somente leitura. Os ícones táticos do mapa permanecem na definição do veículo.
