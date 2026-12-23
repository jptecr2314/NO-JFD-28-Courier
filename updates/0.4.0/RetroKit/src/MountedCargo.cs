using UnityEngine;
using System.Collections;
using System.Linq;

// Single-load rail used by the Courier family and its cargo providers.
// The 0.35 UnitCargo multi-unit bay is independent.
public sealed class MountedCargo : Weapon
{
    public UnitDefinition cargo;
    public float railSpeed=12f,railDelay=.25f,pushDistance=3f,pushSpeed=5f;
    private bool detached,fired;
    private UnitPart attachedPart;
    private Vector3 railVector=Vector3.back;
    private Aircraft host;
    private BayDoor gate;
    public override void AttachToHardpoint(Aircraft a, Hardpoint h, WeaponMount w){
        base.AttachToHardpoint(a,h,w);
        host=a;gate=h.GetCargoDoor();attachedPart=h.transform.GetComponentInParent<UnitPart>();
        railVector=transform.parent.InverseTransformDirection(-a.transform.forward);
        ammo=1;detached=fired=false;
    }
    public void RemoveFromHardpoint(){detached=true;StopAllCoroutines();}
    private void MountedCargo_OnPartDetached(UnitPart p){if(p==attachedPart)RemoveFromHardpoint();}
    public override void ForceRemoval(){RemoveFromHardpoint();base.ForceRemoval();}
    public override int GetAmmoLoaded()=>detached||fired?0:ammo;
    public override int GetAmmoTotal()=>GetAmmoLoaded();
    public override int GetFullAmmo()=>1;
    public override float GetMass()=>cargo&&GetAmmoLoaded()>0?cargo.unitPrefab.GetComponent<Unit>().GetPrefabMass():0;
    public override void Rearm(int n,WeaponStation station){if(n>0){ammo=1;fired=detached=false;gameObject.SetActive(true);}}
    public override void Fire(Unit source,Unit target,Vector3 v,WeaponStation station,GlobalPosition pos){
        if(!host||!gate||!cargo||fired||detached||GameManager.gameState!=GameState.SinglePlayer)return;
        fired=true;ammo=0;StartCoroutine(Travel());
    }
    IEnumerator Travel(){
        yield return new WaitForSeconds(railDelay);
        while(host&&gate&&!gate.IsOpen()){gate.OpenDoor(3f);yield return null;}
        while(host&&gate&&!detached&&Vector3.Dot(transform.position-gate.transform.position,host.transform.forward)>0){
            gate.OpenDoor(3f);
            transform.localPosition+=railVector*(railSpeed*Time.deltaTime);yield return null;
        }
        if(!host||!gate||detached)yield break;
        yield return new WaitForFixedUpdate();
        if(!host||!gate||detached)yield break;
        var spawn=Object.FindObjectOfType<Spawner>();
        var position=transform.position;var rotation=transform.rotation;
        var velocity=host.rb.GetPointVelocity(position)-host.transform.forward*railSpeed;
        gameObject.SetActive(false);
        var unit=spawn.SpawnUnit(cargo,position,rotation,velocity,host,host.Player);
        if(unit&&unit.rb)PushCargoOut(unit.rb);
        detached=true;
    }
    public void PushCargoOut(Rigidbody body){
        var unit=body.GetComponent<Unit>();var col=body.GetComponent<BoxCollider>();
        if(unit&&col)ActivateCargoVehicle(unit,col,col.sharedMaterial);
    }
    public void ActivateCargoVehicle(Unit unit,Collider col,PhysicsMaterial mat){
        
        if(unit is GroundVehicle vehicle && host){if(host.IsLanded())vehicle.DeployFromRamp(host);else vehicle.RpcAirdrop(host);}
    }
}


