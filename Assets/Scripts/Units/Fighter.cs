using System.Collections;
using System.Collections.Generic;
using UnityEngine;

[RequireComponent(typeof(Unit))]
public class Fighter : MonoBehaviour
{
    [SerializeField] private float buildingAutoAttackDistance = 4f;
    [SerializeField] private float buildingAttackRangePadding = 1.5f;

    private Unit unit;
    private Animator animator;

    private List<Team> enemyTeams;
    private List<Team> alliedTeams;

    private GameObject attackTarget;
    private Vector3 positionBeforeAttack;
    private bool attackCommand = false;


    private void Awake()
    {
        unit = GetComponent<Unit>();
        animator = GetComponent<Animator>();

        InitTeams();
    }

    private void Start()
    {
        StartCoroutine(CheckSurroundingsCo());
        StartCoroutine(AttackMoveAreaCheckCo());
    }

    private void Update()
    {
        if (unit.unitState != UnitState.DEAD)
            CheckAttackTarget();
    }

    private void InitTeams()
    {
        if (unit.unitStats.unitTeam == Team.PLAYER)
            enemyTeams = new List<Team>() { Team.ENEMY1, Team.ENEMY2, Team.ENEMY3 };
        else
            enemyTeams = new List<Team>() { Team.PLAYER };

        alliedTeams = new List<Team>() { unit.unitStats.unitTeam };
    }

    private void CheckAttackTarget()
    {
        if (attackTarget == null || unit.unitState == UnitState.ATTACKING)
            return;

        if (!IsValidAttackTarget(attackTarget))
        {
            StopAttackAction();
            return;
        }

        float distanceFromTarget = DistanceFromAttackTarget();
        if (distanceFromTarget <= GetEffectiveAttackRange())
            StartAttack();
        else
            unit.MoveToLocation(GetAttackMovePosition(), true);

        if(!attackCommand)
        {
            float distanceFromInitialSpot = Vector3.Distance(transform.position, positionBeforeAttack);
            if (distanceFromInitialSpot > unit.unitStats.chaseDistance || distanceFromTarget > unit.unitStats.chaseVision)
                StopChase(true);
        }
    }

    public void AttackCommand(GameObject target, bool activeAttack)
    {
        StartCoroutine(AttackComandCo(target, activeAttack));
    }

    private IEnumerator AttackComandCo(GameObject target, bool activeAttack)
    {
        if (unit.worker != null)
            yield return StartCoroutine(unit.worker.StopWorkActionCo());

        if (unit.thingInHand != null)
            unit.thingInHand.gameObject.SetActive(false);
        unit.thingInHand = transform.Find(PrefabManager.instance.weaponInHandName);
        if (unit.thingInHand != null)
            unit.thingInHand.gameObject.SetActive(true);

        if (attackTarget == null && !activeAttack)
            positionBeforeAttack = transform.position;

        attackTarget = target;
        attackCommand = activeAttack;
        animator.SetBool("isFighting", true);
    }

    private void StartAttack()
    {
        if (unit.unitState == UnitState.ATTACKING || attackTarget == null)
            return;

        //unit.NavAgentToNavObstacle();

        StartCoroutine(PerformAttackCo());
    }

    private IEnumerator PerformAttackCo()
    {
        unit.SetImmobile(true);

        unit.unitState = UnitState.ATTACKING;
        Vector3 lookTarget = GetAttackLookPosition();
        transform.LookAt(new Vector3(lookTarget.x, transform.position.y, lookTarget.z));

        animator.SetTrigger("attack");

        yield return new WaitForSeconds(unit.unitStats.attackAnimationDuration);

        if (unit.unitState == UnitState.DEAD)
            yield break;

        if (attackTarget != null && IsValidAttackTarget(attackTarget) && unit.unitState == UnitState.ATTACKING)
            DamageAttackTarget();
        else
            StopAttackAction();

        unit.unitState = UnitState.IDLE;

        unit.SetImmobile(false);
    }

    private bool IsValidAttackTarget(GameObject target)
    {
        if (target == null)
            return false;

        Unit targetUnit = target.GetComponentInParent<Unit>();
        if (targetUnit != null)
            return targetUnit.unitState != UnitState.DEAD && enemyTeams.Contains(targetUnit.unitStats.unitTeam);

        Building targetBuilding = GetTargetBuilding(target);
        if (targetBuilding != null)
            return !targetBuilding.IsDestroyed() && enemyTeams.Contains(targetBuilding.buildingStats.buildingTeam);

        return false;
    }

    private bool IsBuildingAttackTarget()
    {
        return GetTargetBuilding(attackTarget) != null;
    }

    private float GetEffectiveAttackRange()
    {
        if (IsBuildingAttackTarget())
            return unit.unitStats.attackRange + buildingAttackRangePadding;

        return unit.unitStats.attackRange;
    }

    private float DistanceFromAttackTarget()
    {
        Collider targetCollider = GetTargetCollider(attackTarget);

        if (targetCollider != null)
        {
            Vector3 closestPoint = targetCollider.ClosestPoint(transform.position);
            closestPoint.y = transform.position.y;
            return Vector3.Distance(transform.position, closestPoint);
        }

        Vector3 targetPosition = attackTarget.transform.position;
        targetPosition.y = transform.position.y;
        return Vector3.Distance(transform.position, targetPosition);
    }

    private Vector3 GetAttackMovePosition()
    {
        Collider targetCollider = GetTargetCollider(attackTarget);

        if (targetCollider == null)
            return attackTarget.transform.position;

        Vector3 closestPoint = targetCollider.ClosestPoint(transform.position);
        closestPoint.y = transform.position.y;
        Vector3 directionFromTarget = transform.position - closestPoint;
        directionFromTarget.y = 0f;

        if (directionFromTarget.sqrMagnitude < 0.01f)
            directionFromTarget = transform.position - attackTarget.transform.position;

        if (directionFromTarget.sqrMagnitude < 0.01f)
            directionFromTarget = Vector3.forward;

        return closestPoint + directionFromTarget.normalized * Mathf.Max(0.2f, GetEffectiveAttackRange() * 0.5f);
    }

    private Vector3 GetAttackLookPosition()
    {
        Collider targetCollider = GetTargetCollider(attackTarget);

        if (targetCollider != null)
            return targetCollider.ClosestPoint(transform.position);

        return attackTarget.transform.position;
    }

    private Collider GetTargetCollider(GameObject target)
    {
        if (target == null)
            return null;

        Collider targetCollider = target.GetComponent<Collider>();
        if (targetCollider != null && !targetCollider.isTrigger)
            return targetCollider;

        Collider[] childColliders = target.GetComponentsInChildren<Collider>();
        foreach (Collider childCollider in childColliders)
            if (!childCollider.isTrigger)
                return childCollider;

        if (targetCollider == null && childColliders.Length > 0)
            targetCollider = childColliders[0];

        return targetCollider;
    }

    private Building GetTargetBuilding(GameObject target)
    {
        if (target == null)
            return null;

        return target.GetComponentInParent<Building>();
    }

    private void DamageAttackTarget()
    {
        Unit targetUnit = attackTarget.GetComponentInParent<Unit>();
        if (targetUnit != null)
        {
            targetUnit.TakeDamage(unit.unitStats.attackDamage);
            return;
        }

        Building targetBuilding = GetTargetBuilding(attackTarget);
        if (targetBuilding != null)
            targetBuilding.TakeDamage(unit.unitStats.attackDamage);
    }

    private void StopChase(bool returnToInitialPosition)
    {
        StopAttackMove();

        if (returnToInitialPosition)
            unit.MoveToLocation(positionBeforeAttack);
        else
            unit.StopNavAgent();
    }

    private List<GameObject> GetAttackTargetsNearby(float nearbyDistance, List<Team> fromTeams = null)
    {
        List<GameObject> nearbyTargets = new List<GameObject>();
        Collider[] nearbyColliders = Physics.OverlapSphere(transform.position, nearbyDistance);
        foreach (Collider other in nearbyColliders)
        {
            if (other.gameObject.CompareTag("Unit"))
            {
                Unit otherUnit = other.gameObject.GetComponent<Unit>();

                if (otherUnit == null)
                {
                    Debug.LogError("GameObject " + other.gameObject + " tagged as Unit doesn't have Unit script attached");
                    continue;
                }

                if (otherUnit.unitState == UnitState.DEAD)
                    continue;

                if(fromTeams == null || fromTeams.Contains(otherUnit.unitStats.unitTeam))
                    nearbyTargets.Add(otherUnit.gameObject);
            }
            else
            {
                Building otherBuilding = other.gameObject.GetComponentInParent<Building>();
                if (otherBuilding == null)
                    continue;

                if (otherBuilding.IsDestroyed())
                    continue;

                if (HorizontalDistanceTo(ClosestPointTo(otherBuilding.gameObject)) > buildingAutoAttackDistance)
                    continue;

                if (fromTeams == null || fromTeams.Contains(otherBuilding.buildingStats.buildingTeam))
                {
                    if (!nearbyTargets.Contains(otherBuilding.gameObject))
                        nearbyTargets.Add(otherBuilding.gameObject);
                }
            }
        }

        if (nearbyTargets.Contains(unit.gameObject)) 
            nearbyTargets.Remove(unit.gameObject); // excluding self

        return nearbyTargets;
    }

    private IEnumerator CheckSurroundingsCo()
    {
        yield return new WaitForSeconds(unit.unitStats.checkSurroundingsRate);
        StartCoroutine(CheckSurroundingsCo());

        if (unit.unitState != UnitState.IDLE || attackTarget != null) // unit must not be moving and not have an attack target
            yield break;

        if (unit.worker != null && unit.worker.carriedResource.amount > 0)
            yield break;

        List<GameObject> enemyTargetsNearby = GetAttackTargetsNearby(unit.unitStats.checkSurroundingsDistance, enemyTeams);
        List<GameObject> alliedTargetsNearby = GetAttackTargetsNearby(unit.unitStats.alertDistance, alliedTeams);
        
        if (enemyTargetsNearby.Count == 0)
            yield break;

        GameObject closestEnemyTarget = GetClosestTarget(enemyTargetsNearby);
        
        AttackCommand(closestEnemyTarget, false);

        foreach(GameObject alliedTarget in alliedTargetsNearby)
        {
            Unit alliedUnit = alliedTarget.GetComponent<Unit>();
            if (alliedUnit != null && alliedUnit.fighter != null)
                alliedUnit.fighter.AttackCommand(closestEnemyTarget, false);
        }
    }

    private IEnumerator AttackMoveAreaCheckCo()
    {
        yield return new WaitForSeconds(unit.unitStats.checkSurroundingsRate);
        StartCoroutine(AttackMoveAreaCheckCo());

        if (unit.unitState != UnitState.MOVING || attackCommand) //unit must be moving and not have an active attack command
            yield break;

        List<GameObject> enemyTargetsNearby = GetAttackTargetsNearby(unit.unitStats.checkSurroundingsDistance, enemyTeams);

        if (enemyTargetsNearby.Count == 0)
            yield break;

        GameObject closestEnemyTarget = GetClosestTarget(enemyTargetsNearby);

        if (attackTarget != closestEnemyTarget)
            AttackCommand(closestEnemyTarget, false);
    }

    private GameObject GetClosestTarget(List<GameObject> targets)
    {
        if (targets.Count == 0)
            return null;

        GameObject closestTarget = targets[0];
        float minDistanceFromTarget = 9999f;
        foreach (GameObject otherTarget in targets)
        {
            float distanceFromTarget = Vector3.Distance(transform.position, otherTarget.transform.position);
            if (distanceFromTarget < minDistanceFromTarget)
            {
                minDistanceFromTarget = distanceFromTarget;
                closestTarget = otherTarget;
            }
        }
        return closestTarget;
    }

    private Vector3 ClosestPointTo(GameObject target)
    {
        Collider targetCollider = target.GetComponent<Collider>();
        if (targetCollider == null)
            targetCollider = target.GetComponentInChildren<Collider>();

        if (targetCollider != null)
            return targetCollider.ClosestPoint(transform.position);

        return target.transform.position;
    }

    private float HorizontalDistanceTo(Vector3 targetPosition)
    {
        targetPosition.y = transform.position.y;
        return Vector3.Distance(transform.position, targetPosition);
    }

    public void StopAttackMove()
    {
        attackCommand = false;
        attackTarget = null;
        animator.SetBool("isFighting", false);
    }

    /*public IEnumerator StopAttackCo()
    {
        unit.unitState = UnitState.IDLE;
        yield return StartCoroutine(unit.NavObstacleToNavAgent());
    }*/

    /*public IEnumerator StopAttackAction()
    {
        StopAttackMove();
        yield return StartCoroutine(StopAttackCo());
    }*/

    public void StopAttackAction()
    {
        StopAttackMove();
    }

    public GameObject GetAttackTarget()
    {
        return attackTarget;
    }
}
