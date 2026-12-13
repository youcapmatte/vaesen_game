#include "Weapons/VaesenRangedWeaponActor.h"

#include "Anim/VaesenAnimInstance.h"
#include "AbilitySystemComponent.h"
#include "AbilitySystemGlobals.h"
#include "Combat/VaesenGameplayTags.h"
#include "Characters/VaesenBaseCharacter.h"
#include "Characters/VaesenPlayerCharacter.h"
#include "Combat/VaesenCombatLibrary.h"
#include "Components/SkeletalMeshComponent.h"
#include "Components/PoseableMeshComponent.h"
#include "AnimationRuntime.h"
#include "DrawDebugHelpers.h"
#include "Engine/World.h"
#include "GameFramework/PlayerController.h"
#include "GameFramework/CharacterMovementComponent.h"
#include "Inventory/VaesenInventoryComponent.h"
#include "Items/VaesenAmmoItem.h"
#include "Items/VaesenRangedWeaponItem.h"
#include "Kismet/GameplayStatics.h"
#include "Net/UnrealNetwork.h"
#include "UObject/ConstructorHelpers.h"
#include "NiagaraFunctionLibrary.h"
#include "NiagaraSystem.h"
#include "Particles/ParticleSystem.h"
#include "Weapons/VaesenCasing.h"
#include "Weapons/VaesenProjectile.h"

namespace VaesenRanged
{
	const FName Muzzle(TEXT("Muzzle"));
	const FName Eject(TEXT("Eject"));

	/** How far from the shooter's eyes the server accepts an aim origin (lag, camera boom). */
	constexpr float MaxAimOriginDistance = 600.0f;

	/** The lowest an arrow leaves, below the eyes: about where the string is anchored at the jaw. */
	constexpr float BowAnchorBelowEyes = 20.0f;

	// A crossbow mesh's sockets: the ends of the prod, where the string's held at rest and spanned, the bolt's point.
	const FName StringLeft(TEXT("StringLeft"));
	const FName StringRight(TEXT("StringRight"));
	const FName StringRest(TEXT("StringRest"));
	const FName StringSpanned(TEXT("StringSpanned"));
	const FName Bolt(TEXT("BoltPoint"));
	constexpr float StringRadius = 0.2f;
	// Through a reload: the string drawn back over this share of it, the bolt laid on the rail from here.
	constexpr float SpanFrom = 0.15f;
	constexpr float SpanTo = 0.6f;
	constexpr float BoltLaidAt = 0.8f;
	// The hand that hauls the string is on it this share of the reload before it starts back.
	constexpr float HaulReach = 0.07f;

	// A muzzle-loader's ramrod: in the hand from here to here of the reload; how long and thick it is.
	constexpr float RamrodTaken = 0.44f;
	constexpr float RamrodBack = 0.88f;
	constexpr float RamrodLength = 85.0f;
	constexpr float RamrodRadius = 0.35f;

	void SpawnEffectAttached(UFXSystemAsset* Effect, USceneComponent* AttachTo, FName Socket, float Scale)
	{
		if (UNiagaraSystem* Niagara = Cast<UNiagaraSystem>(Effect))
		{
			UNiagaraFunctionLibrary::SpawnSystemAttached(Niagara, AttachTo, Socket, FVector::ZeroVector, FRotator::ZeroRotator,
				FVector(Scale), EAttachLocation::SnapToTarget, true, ENCPoolMethod::None);
		}
		else if (UParticleSystem* Cascade = Cast<UParticleSystem>(Effect))
		{
			UGameplayStatics::SpawnEmitterAttached(Cascade, AttachTo, Socket, FVector::ZeroVector, FRotator::ZeroRotator, FVector(Scale));
		}
	}

	void SpawnEffectAt(UWorld* World, UFXSystemAsset* Effect, const FVector& Location, const FRotator& Rotation, float Scale)
	{
		if (UNiagaraSystem* Niagara = Cast<UNiagaraSystem>(Effect))
		{
			UNiagaraFunctionLibrary::SpawnSystemAtLocation(World, Niagara, Location, Rotation, FVector(Scale));
		}
		else if (UParticleSystem* Cascade = Cast<UParticleSystem>(Effect))
		{
			UGameplayStatics::SpawnEmitterAtLocation(World, Cascade, Location, Rotation, FVector(Scale));
		}
	}
}

AVaesenRangedWeaponActor::AVaesenRangedWeaponActor()
{
	NockedArrow = CreateDefaultSubobject<UStaticMeshComponent>(TEXT("NockedArrow"));
	NockedArrow->SetupAttachment(GetRootComponent());
	NockedArrow->SetCollisionEnabled(ECollisionEnabled::NoCollision);
	NockedArrow->SetGenerateOverlapEvents(false);
	NockedArrow->SetHiddenInGame(true);

	StringBow = CreateDefaultSubobject<UPoseableMeshComponent>(TEXT("StringBow"));
	StringBow->SetupAttachment(GetRootComponent());
	StringBow->SetCollisionEnabled(ECollisionEnabled::NoCollision);
	StringBow->SetGenerateOverlapEvents(false);
	StringBow->SetVisibility(false);

	// A crossbow's string (two thin rods) and the bolt on its rail: placed once the mesh is known (ApplyWeaponMesh).
	static ConstructorHelpers::FObjectFinder<UStaticMesh> Rod(TEXT("/Engine/BasicShapes/Cylinder.Cylinder"));
	for (int32 Index = 0; Index < 2; ++Index)
	{
		StringHalves[Index] = CreateDefaultSubobject<UStaticMeshComponent>(Index == 0 ? TEXT("StringLeft") : TEXT("StringRight"));
		StringHalves[Index]->SetupAttachment(GetRootComponent());
		StringHalves[Index]->SetStaticMesh(Rod.Object);
		StringHalves[Index]->SetCollisionEnabled(ECollisionEnabled::NoCollision);
		StringHalves[Index]->SetGenerateOverlapEvents(false);
		StringHalves[Index]->SetVisibility(false);
	}
	LoadedBolt = CreateDefaultSubobject<UStaticMeshComponent>(TEXT("LoadedBolt"));
	LoadedBolt->SetupAttachment(GetRootComponent());
	LoadedBolt->SetCollisionEnabled(ECollisionEnabled::NoCollision);
	LoadedBolt->SetGenerateOverlapEvents(false);
	LoadedBolt->SetHiddenInGame(true);

	Ramrod = CreateDefaultSubobject<UStaticMeshComponent>(TEXT("Ramrod"));
	Ramrod->SetupAttachment(GetRootComponent());
	Ramrod->SetStaticMesh(Rod.Object);
	Ramrod->SetCollisionEnabled(ECollisionEnabled::NoCollision);
	Ramrod->SetGenerateOverlapEvents(false);
	Ramrod->SetHiddenInGame(true);
}

void AVaesenRangedWeaponActor::ApplyWeaponMesh()
{
	Super::ApplyWeaponMesh();
	// A crossbow: its string and the bolt on the rail, where the mesh's sockets say.
	UMeshComponent* Body = GetWeaponMesh();
	// A muzzle-loader's ramrod rides on the mesh too.
	Ramrod->SetHiddenInGame(true);
	if (Body)
	{
		Ramrod->AttachToComponent(Body, FAttachmentTransformRules::SnapToTargetNotIncludingScale);
		Ramrod->SetMaterial(0, Body->GetMaterial(0));
	}
	bHasCrossbowString = Body && GetNetMode() != NM_DedicatedServer;
	for (const FName Socket : { VaesenRanged::StringLeft, VaesenRanged::StringRight, VaesenRanged::StringRest, VaesenRanged::StringSpanned, VaesenRanged::Bolt })
	{
		bHasCrossbowString = bHasCrossbowString && Body->DoesSocketExist(Socket);
	}
	for (UStaticMeshComponent* Half : StringHalves)
	{
		Half->SetVisibility(bHasCrossbowString);
		if (bHasCrossbowString)
		{
			Half->AttachToComponent(Body, FAttachmentTransformRules::SnapToTargetNotIncludingScale);
			Half->SetMaterial(0, Body->GetMaterial(0));
		}
	}
	LoadedBolt->SetHiddenInGame(true);
	if (bHasCrossbowString)
	{
		LoadedBolt->AttachToComponent(Body, FAttachmentTransformRules::SnapToTargetNotIncludingScale, VaesenRanged::Bolt);
		UpdateCrossbow(0.0f, true);
	}

	// A bow whose string draws: shown in place of the mesh (which stays, hidden, for its sockets), its bow bone at the
	// grip (the actor's origin).
	const UVaesenRangedWeaponItem* Item = GetRangedItem();
	USkeletalMesh* Bow = Item ? Item->StringBowMesh.Get() : nullptr;
	const int32 BowBone = Bow ? Bow->GetRefSkeleton().FindBoneIndex(TEXT("bow")) : INDEX_NONE;
	const int32 StringBone = Bow ? Bow->GetRefSkeleton().FindBoneIndex(TEXT("String")) : INDEX_NONE;
	if (BowBone == INDEX_NONE || StringBone == INDEX_NONE)
	{
		StringBow->SetSkinnedAssetAndUpdate(nullptr);
		StringBow->SetVisibility(false);
		return;
	}
	BowBoneRef = FAnimationRuntime::GetComponentSpaceTransformRefPose(Bow->GetRefSkeleton(), BowBone);
	StringRest = FAnimationRuntime::GetComponentSpaceTransformRefPose(Bow->GetRefSkeleton(), StringBone).GetLocation();
	StringBow->SetSkinnedAssetAndUpdate(Bow);
	StringBow->SetRelativeTransform(BowBoneRef.Inverse());
	StringBow->SetVisibility(true);
	if (UMeshComponent* Mesh = GetWeaponMesh())
	{
		Mesh->SetVisibility(false);
	}
	UpdateString(false);
}

void AVaesenRangedWeaponActor::UpdateString(bool bInHandNow)
{
	if (!StringBow->GetSkinnedAsset())
	{
		return;
	}
	// The pull, in the bow bone's space (zero at rest, and wherever the animation has no BowString curves).
	FVector Pull = FVector::ZeroVector;
	const AVaesenBaseCharacter* Character = GetOwningCharacter();
	const UAnimInstance* Anim = bInHandNow && Character ? Character->GetMesh()->GetAnimInstance() : nullptr;
	if (Anim)
	{
		Pull = FVector(Anim->GetCurveValue(UVaesenAnimInstance::BowStringCurves[0]), Anim->GetCurveValue(UVaesenAnimInstance::BowStringCurves[1]),
			Anim->GetCurveValue(UVaesenAnimInstance::BowStringCurves[2]));
	}
	StringBow->SetBoneLocationByName(TEXT("String"), StringRest + BowBoneRef.TransformVectorNoScale(Pull), EBoneSpaces::ComponentSpace);
}

void AVaesenRangedWeaponActor::UpdateCrossbow(float DeltaSeconds, bool bSnap)
{
	const UVaesenRangedWeaponItem* Item = GetRangedItem();
	const UMeshComponent* Body = GetWeaponMesh();
	if (!bHasCrossbowString || !Item || !Body)
	{
		return;
	}
	// Loaded: spanned, the bolt on the rail. Reloading: the string drawn back through the first part of it, the bolt
	// laid in near its end. Shot (or let down): at rest at once.
	const bool bLoaded = Item->GetLoadedRounds() > 0;
	const bool bReloading = !bLoaded && ReloadSeenTime >= 0.0;
	const float Progress = bReloading ? ReloadProgress : 0.0f;
	const float Target = bLoaded ? 1.0f : FMath::GetMappedRangeValueClamped(FVector2f(VaesenRanged::SpanFrom, VaesenRanged::SpanTo), FVector2f(0.0f, 1.0f), Progress);
	SpanAlpha = bSnap || Target < SpanAlpha ? Target : FMath::FInterpTo(SpanAlpha, Target, DeltaSeconds, 20.0f);

	// Each half from its end of the prod to where the string's held (the mesh's own space).
	const FVector Held = FMath::Lerp(Body->GetSocketTransform(VaesenRanged::StringRest, RTS_Component).GetLocation(),
		Body->GetSocketTransform(VaesenRanged::StringSpanned, RTS_Component).GetLocation(), SpanAlpha);
	const FName Ends[2] = { VaesenRanged::StringLeft, VaesenRanged::StringRight };
	for (int32 Index = 0; Index < 2; ++Index)
	{
		const FVector End = Body->GetSocketTransform(Ends[Index], RTS_Component).GetLocation();
		const FVector Along = Held - End;
		// The engine's cylinder: 100 long (its Z), 50 round.
		StringHalves[Index]->SetRelativeTransform(FTransform(FRotationMatrix::MakeFromZ(Along).ToQuat(), (Held + End) * 0.5,
			FVector(VaesenRanged::StringRadius / 50.0, VaesenRanged::StringRadius / 50.0, Along.Size() / 100.0)));
	}

	const TSubclassOf<UVaesenAmmoItem> AmmoClass = Item->GetLoadedAmmo() ? Item->GetLoadedAmmo() : Item->AcceptedAmmo;
	const UVaesenAmmoItem* Ammo = AmmoClass ? AmmoClass->GetDefaultObject<UVaesenAmmoItem>() : nullptr;
	const bool bBolt = Ammo && Ammo->ProjectileMesh && (bLoaded || Progress >= VaesenRanged::BoltLaidAt);
	if (bBolt)
	{
		if (LoadedBolt->GetStaticMesh() != Ammo->ProjectileMesh)
		{
			LoadedBolt->SetStaticMesh(Ammo->ProjectileMesh);
		}
		// As it flies: its point at the socket, along the socket's X.
		FTransform Offset = Ammo->ProjectileMeshOffset;
		Offset.SetScale3D(Ammo->ProjectileScale);
		LoadedBolt->SetRelativeTransform(Offset);
	}
	LoadedBolt->SetHiddenInGame(!bBolt);
}

bool AVaesenRangedWeaponActor::GetStringHaul(FTransform& OutHold) const
{
	const UMeshComponent* Body = GetWeaponMesh();
	// From a moment before the string starts back (the hand reaches for it) until the latch has it.
	if (!bHasCrossbowString || !Body || ReloadSeenTime < 0.0 || ReloadProgress < VaesenRanged::SpanFrom - VaesenRanged::HaulReach || ReloadProgress > VaesenRanged::SpanTo)
	{
		return false;
	}
	const FVector Held = FMath::Lerp(Body->GetSocketLocation(VaesenRanged::StringRest), Body->GetSocketLocation(VaesenRanged::StringSpanned), SpanAlpha);
	// Over the top of the stock: the palm down on the string (a left palm on a fore-grip faces up: rolled over).
	OutHold = FTransform(Body->GetComponentQuat() * FRotator(0.0, 0.0, 180.0).Quaternion(), Held);
	return true;
}

void AVaesenRangedWeaponActor::UpdateReloadProgress()
{
	const UVaesenRangedWeaponItem* Item = GetRangedItem();
	const AVaesenBaseCharacter* Character = GetOwningCharacter();
	const UAbilitySystemComponent* ASC = Character ? Character->GetAbilitySystemComponent() : nullptr;
	const bool bReloading = Item && IsInHand() && ASC && ASC->HasMatchingGameplayTag(VaesenTags::State_Reloading);
	const double Now = GetWorld()->GetTimeSeconds();
	ReloadSeenTime = bReloading ? (ReloadSeenTime < 0.0 ? Now : ReloadSeenTime) : -1.0;
	ReloadProgress = bReloading ? FMath::Clamp(static_cast<float>(Now - ReloadSeenTime) / FMath::Max(Item->ReloadTime, 0.1f), 0.0f, 1.0f) : 0.0f;
}

bool AVaesenRangedWeaponActor::GetMuzzleLoading(float& OutProgress) const
{
	const UVaesenRangedWeaponItem* Item = GetRangedItem();
	OutProgress = ReloadProgress;
	return Item && Item->ReloadStyle == EVaesenReloadStyle::MuzzleLoading && ReloadSeenTime >= 0.0;
}

void AVaesenRangedWeaponActor::GetLoadingHand(float Progress, float& OutPastMuzzle, float& OutAtBelt, bool& bOutRamrod)
{
	// When (the share of the reload), where along the barrel from the muzzle (cm), and how much at the pouch instead.
	struct FKey { float At; float PastMuzzle; float AtBelt; };
	static const FKey Keys[] = {
		{ 0.00f, -70.0f, 0.0f },
		{ 0.08f, 0.0f, 1.0f },    // to the pouch: a cartridge of powder
		{ 0.15f, 4.0f, 0.0f },    // poured down the muzzle
		{ 0.22f, 4.0f, 0.0f },
		{ 0.28f, 0.0f, 1.0f },    // to the pouch again: the ball
		{ 0.34f, 4.0f, 0.0f },    // set in the muzzle
		{ 0.38f, 4.0f, 0.0f },
		{ VaesenRanged::RamrodTaken, -35.0f, 0.0f },   // the ramrod, from under the barrel
		{ 0.50f, 30.0f, 0.0f },   // drawn clear of the muzzle
		{ 0.56f, 8.0f, 0.0f },    // and three strokes
		{ 0.61f, 26.0f, 0.0f },
		{ 0.66f, 8.0f, 0.0f },
		{ 0.71f, 26.0f, 0.0f },
		{ 0.76f, 8.0f, 0.0f },
		{ 0.82f, 30.0f, 0.0f },   // out again
		{ VaesenRanged::RamrodBack, -35.0f, 0.0f },    // and back under the barrel
		{ 1.00f, -70.0f, 0.0f },
	};
	Progress = FMath::Clamp(Progress, 0.0f, 1.0f);
	int32 Next = 1;
	while (Next < UE_ARRAY_COUNT(Keys) - 1 && Keys[Next].At < Progress)
	{
		++Next;
	}
	const FKey& From = Keys[Next - 1];
	const FKey& To = Keys[Next];
	const float Alpha = FMath::SmoothStep(0.0f, 1.0f, (Progress - From.At) / FMath::Max(To.At - From.At, 0.001f));
	OutPastMuzzle = FMath::Lerp(From.PastMuzzle, To.PastMuzzle, Alpha);
	OutAtBelt = FMath::Lerp(From.AtBelt, To.AtBelt, Alpha);
	bOutRamrod = Progress >= VaesenRanged::RamrodTaken && Progress <= VaesenRanged::RamrodBack;
}

void AVaesenRangedWeaponActor::UpdateRamrod()
{
	const UMeshComponent* Body = GetWeaponMesh();
	float Progress = 0.0f, PastMuzzle = 0.0f, AtBelt = 0.0f;
	bool bRamrod = false;
	const bool bLoading = GetMuzzleLoading(Progress) && Body && Body->DoesSocketExist(VaesenRanged::Muzzle);
	if (bLoading)
	{
		GetLoadingHand(Progress, PastMuzzle, AtBelt, bRamrod);
		// Its sounds, as the loading comes to them: the powder down, the ball set in, each stroke of the ramrod as it
		// goes home, the lock cocked as it's brought up again.
		static const TPair<float, EVaesenWeaponSound> Moments[] = {
			{ 0.15f, EVaesenWeaponSound::ReloadOpen }, { 0.34f, EVaesenWeaponSound::ReloadInsert }, { 0.555f, EVaesenWeaponSound::Ramrod },
			{ 0.655f, EVaesenWeaponSound::Ramrod }, { 0.755f, EVaesenWeaponSound::Ramrod }, { 0.94f, EVaesenWeaponSound::HammerCock } };
		for (const TPair<float, EVaesenWeaponSound>& Moment : Moments)
		{
			if (LastLoadProgress < Moment.Key && Progress >= Moment.Key)
			{
				PlayWeaponSound(Moment.Value);
			}
		}
	}
	LastLoadProgress = bLoading ? Progress : 0.0f;
	Ramrod->SetHiddenInGame(!bRamrod);
	if (!bRamrod)
	{
		return;
	}
	// Along the bore from the hand at its top, as long as it is, but never out through the breech.
	const FTransform Muzzle = Body->GetSocketTransform(VaesenRanged::Muzzle, RTS_Component);
	const FVector Along = Muzzle.GetUnitAxis(EAxis::X);
	const float Bottom = FMath::Max(PastMuzzle - VaesenRanged::RamrodLength, -VaesenRanged::RamrodLength);
	const float Length = FMath::Max(PastMuzzle - Bottom, 1.0f);
	Ramrod->SetRelativeTransform(FTransform(FRotationMatrix::MakeFromZ(Along).ToQuat(), Muzzle.GetLocation() + Along * (Bottom + Length * 0.5f),
		FVector(VaesenRanged::RamrodRadius / 50.0, VaesenRanged::RamrodRadius / 50.0, Length / 100.0)));
}

bool AVaesenRangedWeaponActor::WantsTick() const
{
	// A bow in the hand: its arrow follows the drawing hand (not on a dedicated server: it's only seen); and until a
	// shown arrow is hidden again.
	const UVaesenRangedWeaponItem* Item = GetRangedItem();
	return Super::WantsTick() || (IsInHand() && Item && (Item->NockedArrowMesh || Item->StringBowMesh || bHasCrossbowString || Item->ReloadStyle == EVaesenReloadStyle::MuzzleLoading)
			&& GetNetMode() != NM_DedicatedServer)
		|| (NockedArrow && !NockedArrow->bHiddenInGame);
}

void AVaesenRangedWeaponActor::Tick(float DeltaSeconds)
{
	Super::Tick(DeltaSeconds);
	UpdateNockedArrow();
	UpdateString(IsInHand());
	UpdateReloadProgress();
	UpdateCrossbow(DeltaSeconds, false);
	UpdateRamrod();
}

void AVaesenRangedWeaponActor::UpdateNockedArrow()
{
	const UVaesenRangedWeaponItem* Item = GetRangedItem();
	const AVaesenBaseCharacter* Character = GetOwningCharacter();
	USkeletalMeshComponent* Body = Character ? Character->GetMesh() : nullptr;
	const UAnimInstance* Anim = Body ? Body->GetAnimInstance() : nullptr;
	// Only while nocking or drawing: the aim pose (the pack's "ready" pose) carries the arrow curve too, but aiming
	// alone hasn't taken an arrow from the quiver.
	const UAbilitySystemComponent* ASC = Character ? Character->GetAbilitySystemComponent() : nullptr;
	const bool bDrawing = ASC && ASC->HasMatchingGameplayTag(VaesenTags::State_DrawingBow);
	const bool bCurveShows = bDrawing && Anim && Anim->GetCurveValue(UVaesenAnimInstance::BowArrowCurve) > 0.5f;
	// Loosed: hidden until the animation has put the arrow away too (the next is taken from the quiver).
	if (bArrowLoosed && !bCurveShows)
	{
		bArrowLoosed = false;
	}
	const bool bShown = IsInHand() && Item && Item->NockedArrowMesh && bCurveShows && !bArrowLoosed;
	if (!bShown)
	{
		NockedArrow->SetHiddenInGame(true);
		return;
	}
	if (NockedArrow->GetStaticMesh() != Item->NockedArrowMesh)
	{
		NockedArrow->SetStaticMesh(Item->NockedArrowMesh);
	}
	if (NockedArrow->GetAttachParent() != Body || NockedArrow->GetAttachSocketName() != TEXT("hand_r"))
	{
		NockedArrow->AttachToComponent(Body, FAttachmentTransformRules::SnapToTargetNotIncludingScale, TEXT("hand_r"));
	}
	float Values[6];
	for (int32 Index = 0; Index < 6; ++Index)
	{
		Values[Index] = Anim->GetCurveValue(UVaesenAnimInstance::BowArrowTransformCurves[Index]);
	}
	NockedArrow->SetRelativeLocationAndRotation(FVector(Values[0], Values[1], Values[2]), FRotator(Values[3], Values[4], Values[5]));
	// Held low (no montage: the pose isn't the pack's own draw, whose curves place it): on the string, through the rest.
	// The arrow mesh lies along its Y from the nock.
	const UMeshComponent* Mesh = GetWeaponMesh();
	if (ASC->HasMatchingGameplayTag(VaesenTags::State_DrawingBow) && !ASC->HasMatchingGameplayTag(VaesenTags::State_Aiming) && !Anim->IsAnyMontagePlaying()
		&& StringBow->GetSkinnedAsset() && Mesh && Mesh->DoesSocketExist(TEXT("Muzzle")))
	{
		const FVector Nock = StringBow->GetBoneLocation(TEXT("String"), EBoneSpaces::WorldSpace);
		const FVector Along = (Mesh->GetSocketLocation(TEXT("Muzzle")) - Nock).GetSafeNormal();
		if (!Along.IsNearlyZero())
		{
			NockedArrow->SetWorldLocationAndRotation(Nock, FRotationMatrix::MakeFromYZ(Along, GetActorUpVector()).Rotator());
		}
	}
	NockedArrow->SetHiddenInGame(false);
}

void AVaesenRangedWeaponActor::GetLifetimeReplicatedProps(TArray<FLifetimeProperty>& OutLifetimeProps) const
{
	Super::GetLifetimeReplicatedProps(OutLifetimeProps);
	DOREPLIFETIME_CONDITION(AVaesenRangedWeaponActor, DrawAlpha, COND_SkipOwner);
}

UVaesenRangedWeaponItem* AVaesenRangedWeaponActor::GetRangedItem() const
{
	return Cast<UVaesenRangedWeaponItem>(GetWeaponItem());
}

bool AVaesenRangedWeaponActor::IsOwnersMachine() const
{
	const APawn* Pawn = Cast<APawn>(GetOwner());
	return Pawn && Pawn->IsLocallyControlled();
}

bool AVaesenRangedWeaponActor::NeedsCycle() const
{
	const UVaesenRangedWeaponItem* Item = GetRangedItem();
	// The prediction only bridges the wait for the server: once it has had time to answer, its word stands.
	if (bPredictedNeedsCycle && Item && GetWorld()->GetTimeSeconds() - LastFireTime > Item->CycleTime + 1.0)
	{
		bPredictedNeedsCycle = false;
	}
	return Item && (Item->NeedsCycle() || bPredictedNeedsCycle);
}

EVaesenFireBlock AVaesenRangedWeaponActor::GetFireBlock() const
{
	const UVaesenRangedWeaponItem* Item = GetRangedItem();
	if (!Item)
	{
		return EVaesenFireBlock::NoWeapon;
	}
	if (Item->IsBroken())
	{
		return EVaesenFireBlock::Broken;
	}
	if (Item->IsBow())
	{
		// Bows nock straight from the inventory.
		const AVaesenPlayerCharacter* Player = Cast<AVaesenPlayerCharacter>(GetOwner());
		if ((!Player || Item->CountAmmoIn(Player->GetInventory()) <= 0) && !UVaesenCombatLibrary::IsFreeFire())
		{
			return EVaesenFireBlock::Empty;
		}
	}
	else if (NeedsCycle())
	{
		return EVaesenFireBlock::NeedsCycle;
	}
	else if (Item->GetLoadedRounds() <= 0 && !UVaesenCombatLibrary::IsFreeFire())
	{
		return EVaesenFireBlock::Empty;
	}
	// A little slack for the client's clock being ahead of the server's.
	const double Slack = HasAuthority() && !IsOwnersMachine() ? 0.05 : 0.0;
	if (GetWorld()->GetTimeSeconds() - LastFireTime < Item->FireInterval - Slack)
	{
		return EVaesenFireBlock::TooSoon;
	}
	return EVaesenFireBlock::None;
}

float AVaesenRangedWeaponActor::GetCurrentSpread(bool bAiming) const
{
	const UVaesenRangedWeaponItem* Item = GetRangedItem();
	if (!Item)
	{
		return 0.0f;
	}
	float Spread = bAiming ? Item->SpreadAimed : Item->SpreadHip;
	if (const ACharacter* Character = Cast<ACharacter>(GetOwner()))
	{
		const float MaxSpeed = FMath::Max(Character->GetCharacterMovement()->MaxWalkSpeed, 1.0f);
		Spread += Item->SpreadMoving * FMath::Clamp(Character->GetVelocity().Size2D() / MaxSpeed, 0.0f, 1.0f);
		if (Character->GetCharacterMovement()->IsFalling())
		{
			Spread += Item->SpreadMoving;
		}
	}
	return Spread;
}

FVector AVaesenRangedWeaponActor::ApplySpread(const FVector& Direction, float SpreadDegrees, FRandomStream& Random)
{
	if (SpreadDegrees <= 0.0f)
	{
		return Direction.GetSafeNormal();
	}
	return Random.VRandCone(Direction.GetSafeNormal(), FMath::DegreesToRadians(SpreadDegrees));
}

FVector AVaesenRangedWeaponActor::GetMuzzleLocation() const
{
	FTransform Muzzle;
	if (GetSocketTransform(VaesenRanged::Muzzle, Muzzle))
	{
		return Muzzle.GetLocation();
	}
	// No Muzzle socket: the far end of the mesh along where the weapon points.
	if (const UMeshComponent* Mesh = GetWeaponMesh())
	{
		return GetActorLocation() + GetActorForwardVector() * Mesh->Bounds.SphereRadius;
	}
	return GetActorLocation();
}

FVector AVaesenRangedWeaponActor::FindAimPoint(const FVector& AimOrigin, const FVector& AimDirection, float Range) const
{
	FHitResult Hit;
	FCollisionQueryParams Params(SCENE_QUERY_STAT(VaesenAim), true, this);
	Params.AddIgnoredActor(GetOwner());
	const FVector End = AimOrigin + AimDirection * Range;
	return GetWorld()->LineTraceSingleByChannel(Hit, AimOrigin, End, ECC_Visibility, Params) ? Hit.ImpactPoint : End;
}

bool AVaesenRangedWeaponActor::ServerFire(const FVector& AimOrigin, const FVector& AimDirection, float DrawStrength)
{
	UVaesenRangedWeaponItem* Item = GetRangedItem();
	AVaesenPlayerCharacter* Player = Cast<AVaesenPlayerCharacter>(GetOwner());
	AActor* Shooter = GetOwner();
	if (!HasAuthority() || !Item || !Shooter || GetFireBlock() != EVaesenFireBlock::None)
	{
		UE_LOG(LogVaesenCombat, Display, TEXT("%s: shot refused (%s)"), *GetNameSafe(Shooter), Item ? *UEnum::GetValueAsString(GetFireBlock()) : TEXT("no weapon"));
		return false;
	}

	// The aim must start near the shooter's eyes (the camera can be a few metres behind in third person).
	FVector EyeLocation;
	FRotator EyeRotation;
	Shooter->GetActorEyesViewPoint(EyeLocation, EyeRotation);
	const FVector Direction = AimDirection.GetSafeNormal();
	if (Direction.IsNearlyZero() || FVector::Dist(AimOrigin, EyeLocation) > VaesenRanged::MaxAimOriginDistance)
	{
		UE_LOG(LogVaesenCombat, Warning, TEXT("%s: implausible aim from %s, shot refused."), *GetNameSafe(Shooter), *AimOrigin.ToString());
		return false;
	}

	// Take the round: from the magazine, or (bows) an arrow from the inventory.
	TSubclassOf<UVaesenAmmoItem> AmmoClass;
	if (Item->IsBow())
	{
		AmmoClass = Item->FindAmmoIn(Player ? Player->GetInventory() : nullptr);
		if (!AmmoClass && UVaesenCombatLibrary::IsFreeFire())
		{
			// vaesen.combat.freefire: its usual arrow, none taken.
			AmmoClass = Item->AcceptedAmmo;
		}
		else if (!AmmoClass || Player->GetInventory()->RemoveItemsOfClass(AmmoClass, 1) <= 0)
		{
			return false;
		}
	}
	else
	{
		if (Item->GetLoadedRounds() > 0)
		{
			AmmoClass = Item->GetLoadedAmmo();
			Item->SetLoadedRounds(Item->GetLoadedRounds() - 1, AmmoClass);
		}
		else
		{
			// vaesen.combat.freefire, empty: its usual round, none used.
			AmmoClass = Item->AcceptedAmmo;
		}
		if (Item->HasCycleStep())
		{
			Item->SetNeedsCycle(true);
		}
	}
	LastFireTime = GetWorld()->GetTimeSeconds();
	Item->ApplyWear(Item->WearPerShot);

	// An old gun can fail: the round is spent, nothing leaves the barrel.
	if (Item->MisfireChance > 0.0f && FMath::FRand() < Item->MisfireChance)
	{
		MulticastMisfire();
		return false;
	}

	const UVaesenAmmoItem* Ammo = AmmoClass ? AmmoClass->GetDefaultObject<UVaesenAmmoItem>() : GetDefault<UVaesenAmmoItem>();
	const float Strength = FMath::Clamp(DrawStrength, 0.0f, 1.0f) * (Item->IsBow() || Item->Category == EVaesenWeaponCategory::Crossbow ? Item->MaxDrawStrength : 1.0f);
	const FVaesenDamagePacket Damage = Ammo->GetDamage().Scaled(Item->DamageMultiplier * (Item->IsBow() ? Strength : 1.0f));
	FVector Muzzle = GetMuzzleLocation();
	if (Item->IsBow())
	{
		// A quick shot looses while the bow is still coming up: the arrow leaves from the shoulder, not the hip.
		Muzzle.Z = FMath::Max(Muzzle.Z, EyeLocation.Z - VaesenRanged::BowAnchorBelowEyes);
	}
	const bool bDebug = UVaesenCombatLibrary::IsCombatDebugEnabled();
	FVector TraceEnd = Muzzle + Direction * Item->MaxRange;

	if (Item->ShotType == EVaesenShotType::InstantHit)
	{
		// What the aim hits, then whether the line from the muzzle to it is clear.
		const FVector AimPoint = FindAimPoint(AimOrigin, Direction, Item->MaxRange);
		FHitResult Hit;
		FCollisionQueryParams Params(SCENE_QUERY_STAT(VaesenShot), true, this);
		Params.AddIgnoredActor(Shooter);
		Params.bReturnPhysicalMaterial = true;
		const FVector ShotDirection = (AimPoint - Muzzle).GetSafeNormal();
		if (GetWorld()->LineTraceSingleByChannel(Hit, Muzzle, Muzzle + ShotDirection * Item->MaxRange, ECC_Pawn, Params))
		{
			TraceEnd = Hit.ImpactPoint;
			// Full damage out to the effective range, falling to half at the longest.
			const float Distance = FVector::Dist(Muzzle, Hit.ImpactPoint);
			const float Falloff = FMath::GetMappedRangeValueClamped(FVector2D(Item->EffectiveRange, FMath::Max(Item->MaxRange, Item->EffectiveRange + 1.0f)), FVector2D(1.0f, 0.5f), Distance);
			if (!UVaesenCombatLibrary::ApplyDamagePacket(Shooter, Hit.GetActor(), Damage.Scaled(Falloff), Hit, Item, true, true))
			{
				MulticastImpact(Hit, UVaesenCombatLibrary::GetMainDamageType(Damage), true);
			}
		}
		if (bDebug)
		{
			MulticastDebugLine(Muzzle, TraceEnd, FColor::Orange, 3.0f);
		}
	}
	else
	{
		const FVector AimPoint = FindAimPoint(AimOrigin, Direction, 20000.0f);
		const FVector ShotDirection = (AimPoint - Muzzle).GetSafeNormal();
		FActorSpawnParameters Params;
		Params.Owner = Shooter;
		Params.Instigator = Cast<APawn>(Shooter);
		Params.bDeferConstruction = true;
		Params.SpawnCollisionHandlingOverride = ESpawnActorCollisionHandlingMethod::AlwaysSpawn;
		const FTransform SpawnTransform(ShotDirection.Rotation(), Muzzle);
		UE_LOG(LogVaesenCombat, Display, TEXT("%s fires a %s from %s toward %s (aim from %s)"), *GetNameSafe(Shooter), *GetNameSafe(AmmoClass), *Muzzle.ToCompactString(),
			*AimPoint.ToCompactString(), *AimOrigin.ToCompactString());
		if (AVaesenProjectile* Projectile = GetWorld()->SpawnActor<AVaesenProjectile>(AVaesenProjectile::StaticClass(), SpawnTransform, Params))
		{
			const float Speed = Item->LaunchSpeed * (Item->IsBow() ? FMath::Lerp(0.5f, 1.0f, FMath::Clamp(DrawStrength, 0.0f, 1.0f)) : 1.0f);
			Projectile->InitProjectile(AmmoClass, Damage, Item, ShotDirection * Speed, Item->Effects.TracerOrTrail);
			Projectile->FinishSpawning(SpawnTransform);
		}
		TraceEnd = AimPoint;
	}

	MulticastFired(TraceEnd);
	return true;
}

int32 AVaesenRangedWeaponActor::ServerLoadRounds(int32 MaxRounds)
{
	UVaesenRangedWeaponItem* Item = GetRangedItem();
	const AVaesenPlayerCharacter* Player = Cast<AVaesenPlayerCharacter>(GetOwner());
	UVaesenInventoryComponent* Inventory = Player ? Player->GetInventory() : nullptr;
	if (!HasAuthority() || !Item || !Inventory || Item->IsBow())
	{
		return 0;
	}

	const TSubclassOf<UVaesenAmmoItem> AmmoClass = Item->FindAmmoIn(Inventory);
	const int32 Room = Item->MagazineSize - Item->GetLoadedRounds();
	const int32 Wanted = FMath::Min(Room, MaxRounds);
	if (!AmmoClass || Wanted <= 0)
	{
		return 0;
	}
	const int32 Taken = Inventory->RemoveItemsOfClass(AmmoClass, Wanted);
	if (Taken > 0)
	{
		Item->SetLoadedRounds(Item->GetLoadedRounds() + Taken, AmmoClass);
		// A fresh round goes straight into the chamber when loading by hand.
		Item->SetNeedsCycle(false);
	}
	return Taken;
}

void AVaesenRangedWeaponActor::ServerFinishCycle()
{
	if (UVaesenRangedWeaponItem* Item = GetRangedItem(); Item && HasAuthority())
	{
		Item->SetNeedsCycle(false);
	}
}

void AVaesenRangedWeaponActor::ServerSetDrawAlpha(float Alpha)
{
	if (HasAuthority())
	{
		DrawAlpha = static_cast<uint8>(FMath::Clamp(Alpha, 0.0f, 1.0f) * 255.0f);
		OnRep_DrawAlpha();
	}
}

void AVaesenRangedWeaponActor::OnRep_DrawAlpha()
{
	OnDrawAlphaChanged(GetDrawAlpha());
}

int32 AVaesenRangedWeaponActor::GetSpentRounds() const
{
	const UVaesenRangedWeaponItem* Item = GetRangedItem();
	return Item ? FMath::Max(0, Item->MagazineSize - Item->GetLoadedRounds()) : 0;
}

// --- Cosmetics ---

void AVaesenRangedWeaponActor::MulticastFired_Implementation(FVector_NetQuantize TraceEnd)
{
	if (IsOwnersMachine())
	{
		return;
	}
	const UVaesenRangedWeaponItem* Item = GetRangedItem();
	// The fire montage reaches other machines through the ability system's montage replication (the server plays it).
	const UAbilitySystemComponent* ASC = UAbilitySystemGlobals::GetAbilitySystemComponentFromActor(GetOwner());
	const bool bAiming = ASC && ASC->HasMatchingGameplayTag(VaesenTags::State_Aiming);
	PlayFireCosmetics(Item ? Item->GetFireMontage(bAiming) : nullptr);

	// A bullet passing close to this machine's player (within 3 m of the line, not the shooter) cracks past.
	const APlayerController* Local = GetWorld()->GetFirstPlayerController();
	const APawn* Listener = Local ? Local->GetPawn() : nullptr;
	if (Item && Listener && Listener != GetOwner())
	{
		const FVector Head = Listener->GetPawnViewLocation();
		const FVector Closest = FMath::ClosestPointOnSegment(Head, GetMuzzleLocation(), TraceEnd);
		if (FVector::DistSquared(Closest, Head) < FMath::Square(300.0f) && FVector::DistSquared(Closest, TraceEnd) > FMath::Square(50.0f))
		{
			if (USoundBase* Flyby = Item->GetSound(EVaesenWeaponSound::Flyby))
			{
				UGameplayStatics::PlaySoundAtLocation(this, Flyby, Closest);
			}
		}
	}
}

void AVaesenRangedWeaponActor::MulticastMisfire_Implementation()
{
	PlayWeaponSound(EVaesenWeaponSound::Misfire);
}

void AVaesenRangedWeaponActor::PlayFireCosmetics(UAnimMontage* FireMontage)
{
	LastFireTime = GetWorld()->GetTimeSeconds();
	// A bow: the arrow has left the string; the one in the drawing hand is gone at once (the release animation would carry
	// it back with the hand a moment longer).
	bArrowLoosed = true;
	const UVaesenRangedWeaponItem* Item = GetRangedItem();
	if (Item && Item->HasCycleStep() && IsOwnersMachine() && !HasAuthority())
	{
		bPredictedNeedsCycle = true;
	}
	if (!Item || GetNetMode() == NM_DedicatedServer)
	{
		return;
	}

	UMeshComponent* Mesh = GetWeaponMesh();
	USceneComponent* EffectParent = Mesh ? static_cast<USceneComponent*>(Mesh) : Root.Get();
	const FName MuzzleSocket = Mesh && Mesh->DoesSocketExist(VaesenRanged::Muzzle) ? VaesenRanged::Muzzle : NAME_None;
	VaesenRanged::SpawnEffectAttached(Item->Effects.MuzzleFlash, EffectParent, MuzzleSocket, 1.0f);
	// Smoke stays in the air where the shot was, rather than following the barrel.
	VaesenRanged::SpawnEffectAt(GetWorld(), Item->Effects.MuzzleSmoke, GetMuzzleLocation(), GetActorRotation(), Item->Effects.SmokeScale);

	PlayWeaponSound(EVaesenWeaponSound::Fire);
	PlayWeaponSound(EVaesenWeaponSound::FireDistantTail);
	PlayWeaponSound(EVaesenWeaponSound::GunshotEcho);

	// The trigger finger (an additive or Control Rig curl in the anim Blueprint).
	if (const AVaesenBaseCharacter* Character = GetOwningCharacter())
	{
		if (UVaesenAnimInstance* Anim = Cast<UVaesenAnimInstance>(Character->GetMesh()->GetAnimInstance()))
		{
			Anim->PulseTriggerFinger();
		}
		// The shooter's camera kicks too.
		if (AVaesenPlayerCharacter* Player = Cast<AVaesenPlayerCharacter>(GetOwner()); Player && Player->IsLocallyControlled())
		{
			Player->AddCameraKick(Hold.CameraKick, Hold.RecoilRecovery);
		}
	}

	if (Item->CasingEjection == EVaesenCasingEjection::OnFire)
	{
		EjectCasingsUnlessNotified(EVaesenCasingMoment::Fire, FireMontage, 1);
	}
	OnFired();
}

void AVaesenRangedWeaponActor::PlayDryFire(EVaesenFireBlock Why)
{
	PlayWeaponSound(EVaesenWeaponSound::DryFire);
	LastDryFireTime = GetWorld() ? GetWorld()->GetRealTimeSeconds() : 0.0;
	LastDryFireBlock = Why;
	if (const AVaesenBaseCharacter* Character = GetOwningCharacter())
	{
		if (UVaesenAnimInstance* Anim = Cast<UVaesenAnimInstance>(Character->GetMesh()->GetAnimInstance()))
		{
			Anim->PulseDryTrigger();
		}
	}
}

bool AVaesenRangedWeaponActor::GetLastDryFire(double& OutTime, EVaesenFireBlock& OutWhy) const
{
	OutTime = LastDryFireTime;
	OutWhy = LastDryFireBlock;
	return LastDryFireBlock != EVaesenFireBlock::None;
}

void AVaesenRangedWeaponActor::EjectCasingsAt(EVaesenCasingMoment Moment, int32 Count)
{
	const UVaesenRangedWeaponItem* Item = GetRangedItem();
	if (!Item)
	{
		return;
	}
	const bool bMatches = (Moment == EVaesenCasingMoment::Fire && Item->CasingEjection == EVaesenCasingEjection::OnFire)
		|| (Moment == EVaesenCasingMoment::Cycle && Item->CasingEjection == EVaesenCasingEjection::OnCycle)
		|| (Moment == EVaesenCasingMoment::Reload && Item->CasingEjection == EVaesenCasingEjection::OnReload);
	if (!bMatches)
	{
		return;
	}
	const int32 Casings = Count > 0 ? Count : GetSpentRounds();
	for (int32 Index = 0; Index < Casings; ++Index)
	{
		SpawnCasing();
	}
}

void AVaesenRangedWeaponActor::EjectCasingsUnlessNotified(EVaesenCasingMoment Moment, const UAnimMontage* Montage, int32 Count)
{
	if (!UVaesenCombatLibrary::MontageHasCasingNotify(Montage))
	{
		EjectCasingsAt(Moment, Count);
	}
}

void AVaesenRangedWeaponActor::MulticastActionCosmetics_Implementation(EVaesenCasingMoment Moment, int32 Count)
{
	if (IsOwnersMachine())
	{
		return;
	}
	const UVaesenRangedWeaponItem* Item = GetRangedItem();
	if (!Item)
	{
		return;
	}
	const UAnimMontage* Montage = Moment == EVaesenCasingMoment::Cycle ? Item->GetMontage(&FVaesenWeaponMontages::Cycle) : Item->GetReloadMontage();
	EjectCasingsUnlessNotified(Moment, Montage, Count);
}

void AVaesenRangedWeaponActor::SpawnCasing()
{
	UWorld* World = GetWorld();
	const UVaesenRangedWeaponItem* Item = GetRangedItem();
	if (!World || !Item || World->GetNetMode() == NM_DedicatedServer)
	{
		return;
	}

	FTransform Eject;
	if (!GetSocketTransform(VaesenRanged::Eject, Eject))
	{
		Eject = FTransform(GetActorRotation(), GetActorLocation() + GetActorUpVector() * 4.0f);
	}
	// Out to the right and up, spinning.
	const FVector Out = (Eject.GetRotation().GetRightVector() * 1.0f + Eject.GetRotation().GetUpVector() * 0.6f).GetSafeNormal();
	AVaesenCasing::Spawn(World, Item->CasingMesh, Eject, Out * FMath::FRandRange(180.0f, 260.0f), Item->GetSound(EVaesenWeaponSound::CasingBounce));
}
