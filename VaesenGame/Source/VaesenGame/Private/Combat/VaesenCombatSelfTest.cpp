#include "Combat/VaesenCombatSelfTest.h"

#include "AIController.h"
#include "Animation/AnimInstance.h"
#include "Animation/AnimMontage.h"
#include "Camera/CameraActor.h"
#include "GameFramework/CharacterMovementComponent.h"
#include "Animation/AnimSequence.h"
#include "Components/SkeletalMeshComponent.h"
#include "Components/StaticMeshComponent.h"
#include "UI/Combat/VaesenCombatHUDWidget.h"
#include "UObject/UObjectIterator.h"
#include "Misc/Paths.h"
#include "UnrealClient.h"
#include "Characters/VaesenPlayerCharacter.h"
#include "Combat/VaesenAbilitySystemComponent.h"
#include "Combat/VaesenAttributeSet.h"
#include "Combat/VaesenCombatLibrary.h"
#include "Combat/VaesenGameplayTags.h"
#include "Combat/VaesenTrainingDummy.h"
#include "Engine/Blueprint.h"
#include "Engine/Engine.h"
#include "Engine/World.h"
#include "EngineUtils.h"
#include "InputKeyEventArgs.h"
#include "GameFramework/PlayerStart.h"
#include "HAL/IConsoleManager.h"
#include "Inventory/VaesenEquipmentComponent.h"
#include "Inventory/VaesenInventoryComponent.h"
#include "Items/VaesenAmmoItem.h"
#include "Items/VaesenEquippableItem.h"
#include "Items/VaesenPickup.h"
#include "Interaction/VaesenInteractionComponent.h"
#include "Items/VaesenMeleeWeaponItem.h"
#include "Items/VaesenRangedWeaponItem.h"
#include "TimerManager.h"
#include "Abilities/VaesenGeneralAbilities.h"
#include "Kismet/GameplayStatics.h"
#include "UObject/StrongObjectPtr.h"
#include "Weapons/VaesenCasing.h"
#include "Weapons/VaesenRangedWeaponActor.h"
#include "Weapons/VaesenProjectile.h"
#include "Weapons/VaesenWeaponActor.h"
#include "Weapons/VaesenWeaponData.h"
#include "Anim/VaesenAnimInstance.h"

TStrongObjectPtr<UVaesenCombatSelfTest> UVaesenCombatSelfTest::Current;

namespace VaesenSelfTest
{
	const TCHAR* Weapons = TEXT("/Game/Vaesen/Blueprints/Items/Weapons/");
	const TCHAR* Ammo = TEXT("/Game/Vaesen/Blueprints/Items/Ammo/");
	const TCHAR* Throwables = TEXT("/Game/Vaesen/Blueprints/Items/Throwables/");

	FString Path(const TCHAR* Folder, const TCHAR* Name)
	{
		return FString(Folder) + Name;
	}

	UClass* LoadBlueprintClass(const FString& PackagePath)
	{
		const FString ObjectPath = PackagePath + TEXT(".") + FPackageName::GetShortName(PackagePath) + TEXT("_C");
		return LoadObject<UClass>(nullptr, *ObjectPath, nullptr, LOAD_NoWarn | LOAD_Quiet);
	}

	/** The server's world (in PIE the clients' worlds live in the same process). */
	UWorld* FindAuthorityWorld()
	{
		for (const FWorldContext& Context : GEngine->GetWorldContexts())
		{
			UWorld* World = Context.World();
			if (World && World->IsGameWorld() && World->GetNetMode() != NM_Client)
			{
				return World;
			}
		}
		return nullptr;
	}

	TAutoConsoleVariable<int32> CVarShots(TEXT("vaesen.combat.selftest.shots"), 0,
		TEXT("1: the self-test also takes side-on screenshots of the sword's poses (Saved/Screenshots/SelfTest)."));

	FAutoConsoleCommand Command(
		TEXT("vaesen.combat.selftest"),
		TEXT("Runs the in-map combat check on the server (best in L_CombatTest): a fighter, dummies and the test weapons; PASS/FAIL on screen and in the log."),
		FConsoleCommandDelegate::CreateLambda([]()
		{
			if (UWorld* World = FindAuthorityWorld())
			{
				UVaesenCombatSelfTest::Run(World);
			}
			else
			{
				UE_LOG(LogVaesenCombat, Warning, TEXT("vaesen.combat.selftest: no server world (start Play first)."));
			}
		}));
}

void UVaesenCombatSelfTest::Run(UWorld* InWorld)
{
	if (Current.IsValid())
	{
		UE_LOG(LogVaesenCombat, Warning, TEXT("vaesen.combat.selftest is already running."));
		return;
	}
	Current.Reset(NewObject<UVaesenCombatSelfTest>());
	Current->World = InWorld;
	Current->Start();
}

void UVaesenCombatSelfTest::Say(const FString& Line, const FColor& Color) const
{
	UE_LOG(LogVaesenCombat, Display, TEXT("[selftest] %s"), *Line);
	if (GEngine)
	{
		GEngine->AddOnScreenDebugMessage(-1, 30.0f, Color, FString::Printf(TEXT("[combat selftest] %s"), *Line));
	}
}

void UVaesenCombatSelfTest::Check(bool bPassed, const FString& What)
{
	(bPassed ? Passed : Failed)++;
	Say(FString::Printf(TEXT("%s  %s"), bPassed ? TEXT("PASS") : TEXT("FAIL"), *What), bPassed ? FColor::Green : FColor::Red);
}

bool UVaesenCombatSelfTest::RiflePose(FVector& OutStock, FVector& OutBarrel) const
{
	const UVaesenWeaponItem* Rifle = Fighter && Fighter->GetEquipment() ? Fighter->GetEquipment()->GetDrawnWeapon() : nullptr;
	const AVaesenWeaponActor* Actor = Rifle ? Rifle->GetWeaponActor() : nullptr;
	FTransform Stock, Muzzle;
	if (!Actor || !Actor->GetSocketTransform(TEXT("Stock"), Stock) || !Actor->GetSocketTransform(TEXT("Muzzle"), Muzzle))
	{
		return false;
	}
	OutStock = Stock.GetLocation();
	OutBarrel = (Muzzle.GetLocation() - Stock.GetLocation()).GetSafeNormal();
	return true;
}

int32 UVaesenCombatSelfTest::CountCasings() const
{
	int32 Count = 0;
	for (TActorIterator<AVaesenCasing> It(GetWorld()); It; ++It)
	{
		++Count;
	}
	return Count;
}

void UVaesenCombatSelfTest::CheckLeftPalm(const TCHAR* When)
{
	const UVaesenWeaponItem* Weapon = Fighter && Fighter->GetEquipment() ? Fighter->GetEquipment()->GetDrawnWeapon() : nullptr;
	const AVaesenWeaponActor* Actor = Weapon ? Weapon->GetWeaponActor() : nullptr;
	FTransform LeftGrip;
	if (!Actor || !Actor->GetSocketTransform(TEXT("LeftGrip"), LeftGrip))
	{
		Say(FString::Printf(TEXT("INFO  left hand %s: the weapon has no LeftGrip socket"), When), FColor::Yellow);
		return;
	}
	const FTransform Palm = Fighter->GetMesh()->GetSocketTransform(TEXT("hand_l_weapon"));
	const float Gap = FVector::Dist(Palm.GetLocation(), LeftGrip.GetLocation());
	const float Turn = FMath::RadiansToDegrees(Palm.GetRotation().AngularDistance(LeftGrip.GetRotation()));
	// Which hand bones the animating mesh (the torso) evaluates: the hands mesh copies only those.
	const USkeletalMeshComponent* Torso = Fighter->GetMesh();
	FString Evaluated;
	for (const TCHAR* Bone : { TEXT("hand_l"), TEXT("index_01_l"), TEXT("hand_r"), TEXT("index_01_r") })
	{
		const int32 Index = Torso->GetBoneIndex(Bone);
		const bool bRequired = Index != INDEX_NONE && Torso->RequiredBones.Contains(static_cast<FBoneIndexType>(Index));
		Evaluated += FString::Printf(TEXT(" %s:%s"), Bone, bRequired ? TEXT("yes") : TEXT("NO"));
	}
	Say(FString::Printf(TEXT("INFO  bones the torso animates:%s"), *Evaluated), FColor::Yellow);
	const FString Measured = FString::Printf(TEXT("(%.1f cm, %.0f degrees off)"), Gap, Turn);
	if (GetWorld()->GetNetMode() == NM_DedicatedServer)
	{
		Say(FString::Printf(TEXT("INFO  left hand %s not measured on a dedicated server %s"), When, *Measured), FColor::Yellow);
		return;
	}
	Check(Gap < 2.0f && Turn < 10.0f, FString::Printf(TEXT("the left hand holds LeftGrip %s %s"), When, *Measured));
}

UClass* UVaesenCombatSelfTest::LoadTestClass(const TCHAR* InPath)
{
	UClass* Class = VaesenSelfTest::LoadBlueprintClass(InPath);
	Check(Class != nullptr, FString::Printf(TEXT("asset %s exists (run the commandlet if not)"), *FPackageName::GetShortName(InPath)));
	return Class;
}

void UVaesenCombatSelfTest::Start()
{
	UWorld* InWorld = World.Get();

	// The ammo rules are part of the test: free fire off while it runs.
	if (IConsoleVariable* FreeFire = IConsoleManager::Get().FindConsoleVariable(TEXT("vaesen.combat.freefire")))
	{
		FreeFireBefore = FreeFire->GetInt();
		FreeFire->Set(0, ECVF_SetByCode);
	}

	// 15 m to the side of the first player start, on whatever floor is there.
	FVector Start = FVector::ZeroVector;
	for (TActorIterator<APlayerStart> It(InWorld); It; ++It)
	{
		Start = It->GetActorLocation();
		break;
	}
	Start += FVector(0.0, 1500.0, 0.0);
	FHitResult Ground;
	if (!InWorld->LineTraceSingleByChannel(Ground, Start + FVector(0.0, 0.0, 500.0), Start - FVector(0.0, 0.0, 2000.0), ECC_Visibility))
	{
		Say(TEXT("No floor 15 m beside the player start; run it in L_CombatTest."), FColor::Red);
		Current.Reset();
		return;
	}
	Origin = Ground.ImpactPoint + FVector(0.0, 0.0, 100.0);

	FActorSpawnParameters Params;
	Params.SpawnCollisionHandlingOverride = ESpawnActorCollisionHandlingMethod::AdjustIfPossibleButAlwaysSpawn;
	UClass* FighterClass = VaesenSelfTest::LoadBlueprintClass(TEXT("/Game/Vaesen/Blueprints/Characters/BP_VaesenPlayerCharacter"));
	Fighter = InWorld->SpawnActor<AVaesenPlayerCharacter>(FighterClass ? FighterClass : AVaesenPlayerCharacter::StaticClass(), Origin, FRotator::ZeroRotator, Params);
	Controller = InWorld->SpawnActor<AAIController>(AAIController::StaticClass(), Origin, FRotator::ZeroRotator, Params);
	UClass* DummyClass = VaesenSelfTest::LoadBlueprintClass(TEXT("/Game/Vaesen/Blueprints/Combat/BP_TrainingDummy"));
	UClass* ArmoredClass = VaesenSelfTest::LoadBlueprintClass(TEXT("/Game/Vaesen/Blueprints/Combat/BP_TrainingDummy_Armored"));
	Target = InWorld->SpawnActor<AVaesenTrainingDummy>(DummyClass ? DummyClass : AVaesenTrainingDummy::StaticClass(), Origin + FVector(400.0, 0.0, -10.0), FRotator(0.0, 180.0, 0.0), Params);
	Armored = InWorld->SpawnActor<AVaesenTrainingDummy>(ArmoredClass ? ArmoredClass : AVaesenTrainingDummy::StaticClass(), Origin + FVector(400.0, 250.0, -10.0), FRotator(0.0, 180.0, 0.0), Params);
	Attacker = InWorld->SpawnActor<AVaesenTrainingDummy>(DummyClass ? DummyClass : AVaesenTrainingDummy::StaticClass(), Origin + FVector(150.0, -300.0, -10.0), FRotator(0.0, 180.0, 0.0), Params);
	Spawned = { Fighter, Controller, Target, Armored, Attacker };
	if (!Fighter || !Controller || !Target || !Armored || !Attacker)
	{
		Say(TEXT("Couldn't spawn the fighter and dummies."), FColor::Red);
		Finish();
		return;
	}
	// Aim where the script says, not where the body faces.
	Controller->bSetControlRotationFromPawnOrientation = false;
	Controller->Possess(Fighter);
	Controller->SetControlRotation(FRotator::ZeroRotator);
	Say(FString::Printf(TEXT("Starting at %s"), *Origin.ToCompactString()), FColor::White);

	BuildSteps();
	NextStep = 0;
	InWorld->GetTimerManager().SetTimer(StepTimer, this, &UVaesenCombatSelfTest::RunNextStep, 1.0f, false);
}

void UVaesenCombatSelfTest::RunNextStep()
{
	if (!Fighter || !World.IsValid())
	{
		Finish();
		return;
	}
	if (!Steps.IsValidIndex(NextStep))
	{
		Finish();
		return;
	}
	FStep& Step = Steps[NextStep++];
	if (!Step.Name.IsEmpty())
	{
		Say(Step.Name, FColor::Cyan);
	}
	const float Delay = Step.Action ? Step.Action() : 0.0f;
	World->GetTimerManager().SetTimer(StepTimer, this, &UVaesenCombatSelfTest::RunNextStep, FMath::Max(Delay, 0.01f), false);
}

void UVaesenCombatSelfTest::Finish()
{
	if (IConsoleVariable* FreeFire = IConsoleManager::Get().FindConsoleVariable(TEXT("vaesen.combat.freefire")))
	{
		FreeFire->Set(FreeFireBefore, ECVF_SetByCode);
	}
	if (UWorld* InWorld = World.Get())
	{
		InWorld->GetTimerManager().ClearTimer(StepTimer);
	}
	for (AActor* Actor : Spawned)
	{
		if (IsValid(Actor))
		{
			Actor->Destroy();
		}
	}
	Say(FString::Printf(TEXT("Done: %d passed, %d failed."), Passed, Failed), Failed ? FColor::Red : FColor::Green);
	Current.Reset();
}

bool UVaesenCombatSelfTest::GiveAndEquip(const TCHAR* InPath)
{
	UClass* Class = LoadTestClass(InPath);
	if (!Class)
	{
		return false;
	}
	UVaesenInventoryComponent* Inventory = Fighter->GetInventory();
	Inventory->TryAddItemOfClass(Class, 1);
	UVaesenItem* Item = Inventory->FindItemOfClass(Class);
	return Item && (!Item->IsA<UVaesenEquippableItem>() || Fighter->GetEquipment()->EquipFromInventory(Inventory, Item));
}

void UVaesenCombatSelfTest::Press(uint8 Input) const
{
	Fighter->GetVaesenAbilitySystem()->PressAbilityInput(static_cast<EVaesenAbilityInput>(Input));
}

void UVaesenCombatSelfTest::Release(uint8 Input) const
{
	Fighter->GetVaesenAbilitySystem()->ReleaseAbilityInput(static_cast<EVaesenAbilityInput>(Input));
}

float UVaesenCombatSelfTest::DummyDamage(const AVaesenTrainingDummy* Dummy) const
{
	const UAbilitySystemComponent* ASC = Dummy->GetAbilitySystemComponent();
	return ASC->GetNumericAttribute(UVaesenAttributeSet::GetMaxHealthAttribute()) - ASC->GetNumericAttribute(UVaesenAttributeSet::GetHealthAttribute());
}

void UVaesenCombatSelfTest::ResetAll()
{
	for (AVaesenTrainingDummy* Dummy : { Target.Get(), Armored.Get(), Attacker.Get() })
	{
		Dummy->GetVaesenAbilitySystem()->ResetVitals();
	}
	Fighter->GetVaesenAbilitySystem()->ResetVitals();
	Controller->SetControlRotation(FRotator::ZeroRotator);
}

void UVaesenCombatSelfTest::Shot(const TCHAR* Name, const TCHAR* PackAnim, float PackTime, bool bFromFront, bool bFromBehind)
{
	UWorld* Here = Fighter ? Fighter->GetWorld() : nullptr;
	APlayerController* Viewer = Here ? Here->GetFirstPlayerController() : nullptr;
	if (VaesenSelfTest::CVarShots.GetValueOnGameThread() <= 0 || !Viewer)
	{
		return;
	}
	if (!ShotCamera)
	{
		ShotCamera = Here->SpawnActor<ACameraActor>();
		Spawned.Add(ShotCamera);
	}
	// The HUD (crosshair, notices) would sit over the fighter; a drawn gun adds its own.
	for (TObjectIterator<UUserWidget> Widget; Widget; ++Widget)
	{
		if (Widget->GetWorld() == Here && Widget->IsInViewport())
		{
			Widget->SetVisibility(ESlateVisibility::Collapsed);
		}
	}
	// From the fighter's left, at chest height: him in front, the pack's swordsman behind him. Or close, from ahead
	// and a little to his left, at the hips.
	const FVector Forward = Fighter->GetActorForwardVector();
	const FVector Body = bFromFront ? Fighter->GetActorLocation() - FVector(0.0, 0.0, 15.0)
		: Fighter->GetActorLocation() - Forward * 90.0 + FVector(0.0, 0.0, 20.0);
	const FVector Eye = bFromFront ? Body + Forward * 200.0 - Fighter->GetActorRightVector() * 70.0 + FVector(0.0, 0.0, 10.0)
		: Body - Fighter->GetActorRightVector() * 420.0 + FVector(0.0, 0.0, 20.0);
	if (bFromBehind)
	{
		// Close, from straight behind at the hips: how far the holster stands out from the hip, against the hanging arm.
		const FVector Back = Fighter->GetActorLocation() + FVector(0.0, 0.0, -5.0);
		const FVector BackEye = Back - Forward * 120.0 + FVector(0.0, 0.0, 10.0);
		ShotCamera->SetActorLocationAndRotation(BackEye, (Back - BackEye).Rotation());
	}
	else
	{
		ShotCamera->SetActorLocationAndRotation(Eye, (Body - Eye).Rotation());
	}
	Viewer->SetViewTarget(ShotCamera);

	if (!ShotReference)
	{
		if (UClass* BladeMan = LoadObject<UClass>(nullptr, TEXT("/Game/1HM_Sword_Attacks_Finishers/Mannequin/Character/Mesh/1HMBladeMan.1HMBladeMan_C")))
		{
			FActorSpawnParameters Parameters;
			Parameters.SpawnCollisionHandlingOverride = ESpawnActorCollisionHandlingMethod::AlwaysSpawn;
			ShotReference = Here->SpawnActor<AActor>(BladeMan, FTransform::Identity, Parameters);
			Spawned.Add(ShotReference);
		}
	}
	USkeletalMeshComponent* ReferenceMesh = ShotReference ? ShotReference->FindComponentByClass<USkeletalMeshComponent>() : nullptr;
	UAnimSequence* Pose = PackAnim ? LoadObject<UAnimSequence>(nullptr, PackAnim) : nullptr;
	if (ReferenceMesh)
	{
		ShotReference->SetActorHiddenInGame(!Pose);
		if (Pose)
		{
			// Where the fighter's mesh is, 180 cm behind him (the pack's mannequin faces +Y, as Manny does).
			const FTransform At = Fighter->GetMesh()->GetComponentTransform();
			ShotReference->SetActorLocationAndRotation(At.GetLocation() + (bFromBehind ? Fighter->GetActorRightVector() * 100.0 : -Forward * 180.0), At.GetRotation());
			ReferenceMesh->SetAnimationMode(EAnimationMode::AnimationSingleNode);
			ReferenceMesh->PlayAnimation(Pose, false);
			ReferenceMesh->SetPosition(PackTime, false);
			ReferenceMesh->SetPlayRate(0.0f);
			ReferenceMesh->TickAnimation(0.0f, false);
			ReferenceMesh->RefreshBoneTransforms();
			ReferenceMesh->UpdateChildTransforms();

			// Both blades, in each body's own frame (the pack's sword is its mesh's Z, ours the weapon's X).
			const UStaticMeshComponent* PackSword = ShotReference->FindComponentByClass<UStaticMeshComponent>();
			const UVaesenWeaponItem* Weapon = Fighter->GetEquipment()->GetDrawnWeapon();
			const AVaesenWeaponActor* Held = Weapon ? Weapon->GetWeaponActor() : nullptr;
			if (PackSword && Held)
			{
				const FVector Theirs = ReferenceMesh->GetComponentQuat().UnrotateVector(PackSword->GetComponentQuat().GetAxisZ());
				const FVector Ours = Fighter->GetMesh()->GetComponentQuat().UnrotateVector(Held->GetActorQuat().GetAxisX());
				const FVector TheirHand = ReferenceMesh->GetComponentTransform().InverseTransformPosition(ReferenceMesh->GetBoneLocation(TEXT("hand_r")));
				const FVector OurHand = Fighter->GetMesh()->GetComponentTransform().InverseTransformPosition(Fighter->GetMesh()->GetBoneLocation(TEXT("hand_r")));
				Say(FString::Printf(TEXT("INFO  %s: pack blade %s hand %s | ours blade %s hand %s (mesh frame; +Y ahead, -X his right)"), Name,
					*Theirs.ToCompactString(), *TheirHand.ToCompactString(), *Ours.ToCompactString(), *OurHand.ToCompactString()), FColor::Yellow);
			}
		}
	}
	FScreenshotRequest::RequestScreenshot(FPaths::ProjectSavedDir() / TEXT("Screenshots/SelfTest") / (FString(Name) + TEXT(".png")), false, false);
}

void UVaesenCombatSelfTest::BuildSteps()
{
	using namespace VaesenSelfTest;
	const uint8 Attack = static_cast<uint8>(EVaesenAbilityInput::Attack);
	const uint8 Heavy = static_cast<uint8>(EVaesenAbilityInput::HeavyAttack);
	const uint8 AimOrBlock = static_cast<uint8>(EVaesenAbilityInput::AimOrBlock);
	const uint8 RangedGuard = static_cast<uint8>(EVaesenAbilityInput::RangedGuard);
	const uint8 Reload = static_cast<uint8>(EVaesenAbilityInput::Reload);
	const uint8 Throw = static_cast<uint8>(EVaesenAbilityInput::Throw);
	const uint8 Holster = static_cast<uint8>(EVaesenAbilityInput::Holster);
	UVaesenEquipmentComponent* Equipment = Fighter->GetEquipment();
	UVaesenInventoryComponent* Inventory = Fighter->GetInventory();
	UVaesenAbilitySystemComponent* ASC = Fighter->GetVaesenAbilitySystem();
	const auto Tap = [this](uint8 Input) { Press(Input); Release(Input); };
	const auto AmmoDamage = [](const TCHAR* Name)
	{
		const UClass* Class = LoadBlueprintClass(Path(Ammo, Name));
		return Class ? Class->GetDefaultObject<UVaesenAmmoItem>()->GetDamage() : FVaesenDamagePacket();
	};

	// --- Pickups: the interaction trace finds them, and picking one up puts it in the inventory ---
	Steps.Add({ TEXT("Pickups"), [this]()
	{
		int32 Total = 0;
		TArray<FString> Missed;
		TArray<AActor*> Pickups;
		for (TActorIterator<AVaesenPickup> It(World.Get()); It; ++It)
		{
			Pickups.Add(*It);
		}
		for (TActorIterator<AVaesenPickup> It(World.Get()); It; ++It)
		{
			// The same sweep as the interaction trace (10 cm sphere, Visibility), from above onto it.
			FHitResult Hit;
			const FVector Location = It->GetActorLocation();
			// Only this pickup: neighbours lying close by don't count against it.
			FCollisionQueryParams Params(SCENE_QUERY_STAT(VaesenSelfTestPickup), false);
			for (AActor* Other : Pickups)
			{
				if (Other != *It)
				{
					Params.AddIgnoredActor(Other);
				}
			}
			const bool bFound = World->SweepSingleByChannel(Hit, Location + FVector(0.0, 0.0, 80.0), Location - FVector(0.0, 0.0, 20.0),
				FQuat::Identity, ECC_Visibility, FCollisionShape::MakeSphere(10.0f), Params) && Hit.GetActor() == *It;
			Total++;
			if (!bFound)
			{
				Missed.Add(It->GetItem() ? It->GetItem()->GetClass()->GetName() : It->GetName());
			}
		}
		Check(Missed.Num() == 0, FString::Printf(TEXT("the interaction trace finds all %d pickups in the map%s"), Total,
			Missed.Num() ? *FString::Printf(TEXT(" (missed: %s)"), *FString::Join(Missed, TEXT(", "))) : TEXT("")));

		// A rifle pickup of our own beside the fighter, picked up through its interaction.
		UClass* RifleClass = LoadTestClass(*Path(Weapons, TEXT("BP_Weapon_KragRifle")));
		UClass* PickupClass = LoadBlueprintClass(TEXT("/Game/Vaesen/Blueprints/Interaction/BP_Pickup"));
		FActorSpawnParameters Params;
		Params.SpawnCollisionHandlingOverride = ESpawnActorCollisionHandlingMethod::AlwaysSpawn;
		AVaesenPickup* Pickup = World->SpawnActor<AVaesenPickup>(PickupClass ? PickupClass : AVaesenPickup::StaticClass(), Origin + FVector(80.0, 0.0, -95.0), FRotator::ZeroRotator, Params);
		if (Pickup && RifleClass)
		{
			Spawned.Add(Pickup);
			Pickup->InitializePickup(RifleClass, 1);
			UVaesenInteractionComponent* Interaction = Pickup->FindComponentByClass<UVaesenInteractionComponent>();
			Check(Interaction && Interaction->CanInteract(Fighter), TEXT("the fighter may pick up the rifle"));
			if (Interaction)
			{
				// As the E key does: begin (instant interactions complete at once), complete, let go.
				Interaction->BeginInteract(Fighter);
				if (IsValid(Pickup))
				{
					Interaction->Interact(Fighter);
				}
				if (IsValid(Pickup))
				{
					Interaction->EndInteract(Fighter);
				}
			}
			Check(Fighter->GetInventory()->HasItem(RifleClass), TEXT("picked up: the rifle is in the inventory"));
			Fighter->GetInventory()->RemoveItemsOfClass(RifleClass, 1);
		}
		return 0.5f;
	} });

	// --- Revolver: equip, draw, reload from the inventory, fire, armored target ---
	Steps.Add({ TEXT("Revolver"), [this, Tap, Holster]()
	{
		ResetAll();
		Check(GiveAndEquip(*Path(Weapons, TEXT("BP_Weapon_Revolver"))), TEXT("revolver equipped (sidearm)"));
		return 0.5f;
	} });
	// Holstered on the right hip, the muzzle down.
	Steps.Add({ FString(), [this, Tap, Holster]()
	{
		Shot(TEXT("12a_RevolverHolstered"), nullptr, 0.0f, false, true);
		const UVaesenWeaponItem* Revolver = Fighter->GetEquipment()->GetWeaponInSlot(EVaesenEquipmentSlot::Sidearm);
		const AVaesenWeaponActor* Holstered = Revolver ? Revolver->GetWeaponActor() : nullptr;
		const FVector Pelvis = Fighter->GetMesh()->GetSocketLocation(TEXT("pelvis"));
		const float Right = Holstered ? FVector::DotProduct(Holstered->GetActorLocation() - Pelvis, Fighter->GetActorRightVector()) : 0.0f;
		const float Down = Holstered ? -Holstered->GetActorForwardVector().Z : 0.0f;
		Check(Holstered && !Holstered->IsInHand() && Right > 8.0f && Down > 0.7f, FString::Printf(TEXT("the holstered revolver is on the right hip, muzzle down (%.0f cm right of the pelvis, %.2f down; %s)"),
			Right, Down, Revolver ? *Revolver->SheathSocket.ToString() : TEXT("-")));
		Tap(Holster);
		return 0.4f;
	} });
	Steps.Add({ FString(), [this]() { Shot(TEXT("12b_RevolverDrawing"), nullptr, 0.0f, false, true); return 1.0f; } });
	Steps.Add({ FString(), [this, Equipment, Inventory, Tap, Reload]()
	{
		Shot(TEXT("12c_RevolverRelaxed"), nullptr, 0.0f, false, true);
		const UVaesenRangedWeaponItem* Revolver = Cast<UVaesenRangedWeaponItem>(Equipment->GetDrawnWeapon());
		Check(Revolver != nullptr, TEXT("H drew it"));
		if (UClass* Cartridges = LoadTestClass(*Path(Ammo, TEXT("BP_Ammo_RevolverCartridge"))))
		{
			Inventory->TryAddItemOfClass(Cartridges, 12);
		}
		Tap(Reload);
		return Revolver ? Revolver->ReloadTime * Revolver->MagazineSize + 0.5f : 0.1f;
	} });
	Steps.Add({ FString(), [this, Equipment, Tap, Attack, AimOrBlock]()
	{
		const UVaesenRangedWeaponItem* Revolver = Cast<UVaesenRangedWeaponItem>(Equipment->GetDrawnWeapon());
		Check(Revolver && Revolver->GetLoadedRounds() == Revolver->MagazineSize, TEXT("reloaded round by round to full"));
		// Aimed: the hip spread (4 degrees) can miss a dummy 4 m off.
		Press(AimOrBlock);
		Tap(Attack);
		Release(AimOrBlock);
		return 0.3f;
	} });
	const FVaesenDamagePacket Cartridge = AmmoDamage(TEXT("BP_Ammo_RevolverCartridge"));
	Steps.Add({ FString(), [this, Cartridge, Tap, Attack]()
	{
		Check(FMath::IsNearlyEqual(DummyDamage(Target), Cartridge.GetTotal()), FString::Printf(TEXT("shot hit the dummy for %.0f (got %.0f)"), Cartridge.GetTotal(), DummyDamage(Target)));
		// Turn to the armored dummy and fire again.
		const FVector ToArmored = Armored->GetActorLocation() - Fighter->GetPawnViewLocation();
		Controller->SetControlRotation(ToArmored.Rotation());
		return 0.5f;
	} });
	Steps.Add({ FString(), [this, Tap, Attack, AimOrBlock]()
	{
		// After the fire interval.
		Press(AimOrBlock);
		Tap(Attack);
		Release(AimOrBlock);
		return 0.5f;
	} });
	// Aimed, the revolver is held out at arm's length: along the aim, its sight line through the eye.
	Steps.Add({ FString(), [this, AimOrBlock]() { Press(AimOrBlock); return 0.7f; } });
	Steps.Add({ FString(), [this, Equipment, AimOrBlock]()
	{
		Shot(TEXT("12_RevolverAim"), nullptr, 0.0f, true);
		Check(!Fighter->CanJump(), TEXT("aiming the revolver: can't jump"));
		const UVaesenWeaponItem* Revolver = Equipment->GetDrawnWeapon();
		const AVaesenWeaponActor* Actor = Revolver ? Revolver->GetWeaponActor() : nullptr;
		FTransform Muzzle, Sight;
		if (Actor && Actor->GetSocketTransform(TEXT("Muzzle"), Muzzle) && Actor->GetSocketTransform(TEXT("Sight"), Sight))
		{
			FRotator Aim = Fighter->GetBaseAimRotation();
			Aim.Roll = 0.0f;
			// Along the bore (sight to muzzle; the grip is below it).
			const float Alignment = FVector::DotProduct((Muzzle.GetLocation() - Sight.GetLocation()).GetSafeNormal(), Aim.Vector());
			const FVector Eye = UVaesenAnimInstance::EyePoint(Fighter->GetMesh());
			const FVector ToEye = Eye + Aim.RotateVector(Actor->Hold.AimSightOffset) - Sight.GetLocation();
			const FVector Line = Sight.GetRotation().GetForwardVector();
			const float EyeGap = (ToEye - Line * FVector::DotProduct(ToEye, Line)).Size();
			const float Reach = FVector::DotProduct(Sight.GetLocation() - Eye, Aim.Vector());
			const FString Measured = FString::Printf(TEXT("(barrel along the aim %.2f, sight %.0f cm out from the eye, sight line %.1f cm from the eye)"), Alignment, Reach, EyeGap);
			if (GetWorld()->GetNetMode() == NM_DedicatedServer)
			{
				Say(TEXT("INFO  pistol aim not measured on a dedicated server ") + Measured, FColor::Yellow);
			}
			else
			{
				Check(Alignment > 0.97f && EyeGap < 4.0f && Reach > 35.0f, TEXT("aimed, the revolver is held out at arm's length, sights at the eye ") + Measured);
			}
		}
		Release(AimOrBlock);
		return 0.3f;
	} });
	Steps.Add({ FString(), [this, Cartridge, Equipment]()
	{
		const float Expected = FMath::Max(0.0f, Cartridge.GetTotal() - Armored->ProtectionPiercing);
		Check(FMath::IsNearlyEqual(DummyDamage(Armored), Expected), FString::Printf(TEXT("armored dummy took %.0f after protection (got %.0f)"), Expected, DummyDamage(Armored)));
		Equipment->RequestSheathe();
		return 1.0f;
	} });

	// --- Krag: magazine reload, projectile, automatic bolt cycle ---
	Steps.Add({ TEXT("Krag-Jørgensen"), [this, Equipment, Inventory, Holster, Tap]()
	{
		ResetAll();
		Check(GiveAndEquip(*Path(Weapons, TEXT("BP_Weapon_KragRifle"))), TEXT("rifle equipped (main hand)"));
		if (UClass* Cartridges = LoadTestClass(*Path(Ammo, TEXT("BP_Ammo_KragCartridge"))))
		{
			Inventory->TryAddItemOfClass(Cartridges, 10);
		}
		Tap(Holster);
		return 1.2f;
	} });
	Steps.Add({ FString(), [this, Equipment, Tap, Attack, Reload]()
	{
		const UVaesenRangedWeaponItem* Rifle = Cast<UVaesenRangedWeaponItem>(Equipment->GetDrawnWeapon());
		Check(Rifle && Rifle->Category == EVaesenWeaponCategory::Rifle, TEXT("H drew the rifle (main hand before sidearm)"));
		CheckLeftPalm(TEXT("from the hip"));
		// Fired empty first: nothing comes out, and the HUD is told why.
		Tap(Attack);
		Tap(Reload);
		return Rifle ? Rifle->ReloadTime + 0.3f : 0.1f;
	} });
	Steps.Add({ FString(), [this, Equipment, ASC, AimOrBlock, RangedGuard]()
	{
		const UVaesenRangedWeaponItem* Rifle = Cast<UVaesenRangedWeaponItem>(Equipment->GetDrawnWeapon());
		Check(Rifle && Rifle->GetLoadedRounds() == Rifle->MagazineSize, TEXT("magazine loaded at once"));
		double DryTime;
		EVaesenFireBlock Why;
		const AVaesenRangedWeaponActor* RifleActor = Rifle ? Cast<AVaesenRangedWeaponActor>(Rifle->GetWeaponActor()) : nullptr;
		Check(RifleActor && RifleActor->GetLastDryFire(DryTime, Why) && Why == EVaesenFireBlock::Empty, TEXT("fired empty: a dry click, the HUD told it was empty"));
		// Its sounds (from the WeaponVerse1 pack, when it's installed: -run=VaesenSoundSetup).
		if (Rifle && Rifle->SoundSet)
		{
			Check(Rifle->GetSound(EVaesenWeaponSound::Fire) && Rifle->GetSound(EVaesenWeaponSound::Cycle) && Rifle->GetSound(EVaesenWeaponSound::Flyby),
				FString::Printf(TEXT("the Krag has its shot, bolt and bullet-crack sounds (%s)"), *GetNameSafe(Rifle->SoundSet)));
		}
		else
		{
			Say(TEXT("INFO  the Krag has no sound set yet (install WeaponVerse1, run -run=VaesenSoundSetup)"), FColor::Yellow);
		}
		// Ctrl + right mouse guards with the rifle (held across the chest), and doesn't aim. Facing the attacker.
		Controller->SetControlRotation((Attacker->GetActorLocation() - Fighter->GetActorLocation()).Rotation());
		Press(RangedGuard);
		Check(!ASC->HasMatchingGameplayTag(VaesenTags::State_Aiming) && ASC->HasMatchingGameplayTag(VaesenTags::State_Blocking),
			TEXT("Ctrl + right mouse: the rifle guards rather than aims"));
		return 0.6f;
	} });
	Steps.Add({ FString(), [this, Equipment, ASC]()
	{
		Shot(TEXT("8a_RifleGuard"), nullptr, 0.0f, true);
		const UVaesenAnimInstance* Anim = Cast<UVaesenAnimInstance>(Fighter->GetMesh()->GetAnimInstance());
		// Across the chest: the barrel mostly level and to his left, both hands on it.
		const UVaesenWeaponItem* Krag = Equipment->GetDrawnWeapon();
		const AVaesenWeaponActor* Actor = Krag ? Krag->GetWeaponActor() : nullptr;
		const FVector Barrel = Actor ? Actor->GetActorForwardVector() : FVector::ZeroVector;
		const float Across = FVector::DotProduct(Barrel, -Fighter->GetActorRightVector());
		Check(Anim && Anim->GetGuardBlend() > 0.9f && Across > 0.6f, FString::Printf(TEXT("the rifle held across the chest (guard %.2f, barrel %.2f to his left)"),
			Anim ? Anim->GetGuardBlend() : 0.0f, Across));
		// A blow on it (past the parry window: a block): it's knocked back, and it wears four times as hard as a blade.
		const float DurabilityBefore = Krag ? Krag->GetDurability() : 0.0f;
		const float HealthBefore = ASC->GetNumericAttribute(UVaesenAttributeSet::GetHealthAttribute());
		FVaesenDamagePacket Swing;
		Swing.Entries.Emplace(VaesenTags::Damage_Slashing, 10.0f);
		UVaesenCombatLibrary::ApplyDamagePacket(Attacker, Fighter, Swing, FHitResult(), nullptr);
		const float Absorbed = 10.0f - (HealthBefore - ASC->GetNumericAttribute(UVaesenAttributeSet::GetHealthAttribute()));
		const float Worn = Krag ? DurabilityBefore - Krag->GetDurability() : 0.0f;
		Check(Absorbed > 0.0f && FMath::IsNearlyEqual(Worn, Absorbed * 4.0f, 0.1f), FString::Printf(TEXT("a blow on the rifle's guard: blocked (%.1f of 10), worn four times that (%.1f)"), Absorbed, Worn));
		return 0.08f;
	} });
	Steps.Add({ FString(), [this, AimOrBlock, RangedGuard, ASC]()
	{
		Shot(TEXT("8b_RifleGuardKnocked"), nullptr, 0.0f, true);
		const UVaesenAnimInstance* Anim = Cast<UVaesenAnimInstance>(Fighter->GetMesh()->GetAnimInstance());
		Check(Anim && Anim->GetGuardKnock() > 0.3f, FString::Printf(TEXT("the blow knocks the rifle back into the chest (knock %.2f)"), Anim ? Anim->GetGuardKnock() : 0.0f));
		Release(RangedGuard);
		// Aimed (hip fire spreads 5 degrees with a rifle and can miss at 4 m).
		Controller->SetControlRotation(FRotator::ZeroRotator);
		Press(AimOrBlock);
		Check(ASC->HasMatchingGameplayTag(VaesenTags::State_Aiming), TEXT("right mouse aims the rifle"));
		Check(!Fighter->CanJump(), TEXT("aiming the rifle: can't jump"));
		return 0.8f;
	} });
	Steps.Add({ FString(), [this, Equipment, Tap, Attack, AimOrBlock]()
	{
		// Shouldered: the barrel along the aim, the stock at the shoulder (the anim graph's shoulder aim).
		const UVaesenWeaponItem* Rifle = Equipment->GetDrawnWeapon();
		const AVaesenWeaponActor* Actor = Rifle ? Rifle->GetWeaponActor() : nullptr;
		FTransform Muzzle, Stock;
		if (Actor && Actor->GetSocketTransform(TEXT("Muzzle"), Muzzle) && Actor->GetSocketTransform(TEXT("Stock"), Stock))
		{
			const FVector Along = Fighter->GetBaseAimRotation().Vector();
			const float Alignment = FVector::DotProduct((Muzzle.GetLocation() - Stock.GetLocation()).GetSafeNormal(), Along);
			// The butt in the shoulder pocket (not floating over the shoulder, not down at the chest)...
			const USkeletalMeshComponent* Body = Fighter->GetMesh();
			const float ToShoulder = FVector::Dist(Stock.GetLocation(), UVaesenAnimInstance::ShoulderPocket(Body, Fighter->GetBaseAimRotation()));
			const float BelowHead = Body->GetSocketLocation(TEXT("head")).Z - Stock.GetLocation().Z;
			// ...and the eye looking down the sights: the sight line passes through the eye.
			FTransform Sight;
			Actor->GetSocketTransform(TEXT("Sight"), Sight);
			FRotator Aim = Fighter->GetBaseAimRotation();
			Aim.Roll = 0.0f;
			const FVector ToEye = UVaesenAnimInstance::EyePoint(Body) + Aim.RotateVector(Actor->Hold.AimSightOffset) - Sight.GetLocation();
			const FVector Line = Sight.GetRotation().GetForwardVector();
			const float EyeGap = (ToEye - Line * FVector::DotProduct(ToEye, Line)).Size();
			const FString Measured = FString::Printf(TEXT("(barrel along the aim %.2f, stock %.1f cm from the shoulder pocket, %.0f cm below the head, sight line %.1f cm from the eye)"),
				Alignment, ToShoulder, BelowHead, EyeGap);
			if (GetWorld()->GetNetMode() == NM_DedicatedServer)
			{
				Say(TEXT("INFO  shoulder aim not measured on a dedicated server (the pose is the clients') ") + Measured, FColor::Yellow);
			}
			else
			{
				Check(Alignment > 0.98f && ToShoulder < 2.0f && EyeGap < 4.0f, TEXT("the aimed rifle is shouldered ") + Measured);
			}
		}
		CheckLeftPalm(TEXT("aimed"));
		// Fire and keep aiming: the bolt is worked at the shoulder.
		CasingsBefore = CountCasings();
		RiflePose(RestStock, RestBarrel);
		Tap(Attack);
		return 0.05f;
	} });
	Steps.Add({ FString(), [this]()
	{
		// The kick, just after the shot: the muzzle up, the butt and shoulder driven back.
		FVector Stock, Barrel;
		if (RiflePose(Stock, Barrel) && GetWorld()->GetNetMode() != NM_DedicatedServer)
		{
			const float Climb = FMath::RadiansToDegrees(FMath::Asin(FMath::Clamp(Barrel.Z, -1.0, 1.0)) - FMath::Asin(FMath::Clamp(RestBarrel.Z, -1.0, 1.0)));
			const float Back = -FVector::DotProduct(Stock - RestStock, RestBarrel);
			Check(Climb > 3.0f && Back > 2.0f, FString::Printf(TEXT("the shot kicks (muzzle up %.1f degrees, butt and shoulder back %.1f cm)"), Climb, Back));
		}
		return 0.2f;
	} });
	Steps.Add({ FString(), [this, ASC, Equipment]()
	{
		Check(ASC->HasMatchingGameplayTag(VaesenTags::State_Cycling), TEXT("bolt worked by itself after the shot"));
		// Mid-cycle: still shouldered and the left hand on the rifle; the right hand off the grip, on the bolt.
		const UVaesenWeaponItem* Rifle = Equipment->GetDrawnWeapon();
		const AVaesenWeaponActor* Actor = Rifle ? Rifle->GetWeaponActor() : nullptr;
		FTransform Stock, Bolt;
		if (Actor && Actor->GetSocketTransform(TEXT("Stock"), Stock) && Actor->GetSocketTransform(TEXT("Bolt"), Bolt) && GetWorld()->GetNetMode() != NM_DedicatedServer)
		{
			const USkeletalMeshComponent* Body = Fighter->GetMesh();
			const float ToShoulder = FVector::Dist(Stock.GetLocation(), UVaesenAnimInstance::ShoulderPocket(Body, Fighter->GetBaseAimRotation()));
			const FVector Palm = Body->GetSocketLocation(UVaesenWeaponCategoryDefaults::Get()->MainHandSocket);
			const float OffGrip = FVector::Dist(Palm, Actor->GetActorLocation());
			const float ToBolt = FVector::Dist(Palm, Bolt.GetLocation());
			Check(ToShoulder < 3.0f && OffGrip > 5.0f && ToBolt < 15.0f, FString::Printf(TEXT("working the bolt at the shoulder (stock %.1f cm from the pocket; right hand %.0f cm off the grip, %.0f cm from the bolt)"),
				ToShoulder, OffGrip, ToBolt));
		}
		CheckLeftPalm(TEXT("working the bolt"));
		return 0.45f;
	} });
	Steps.Add({ FString(), [this, AimOrBlock]()
	{
		Check(CountCasings() > CasingsBefore, TEXT("the spent case flew out as the bolt came back"));
		Release(AimOrBlock);
		return 0.8f;
	} });
	const FVaesenDamagePacket Krag = AmmoDamage(TEXT("BP_Ammo_KragCartridge"));
	Steps.Add({ FString(), [this, Equipment, Krag, Tap, Attack]()
	{
		const UVaesenRangedWeaponItem* Rifle = Cast<UVaesenRangedWeaponItem>(Equipment->GetDrawnWeapon());
		Check(Rifle && !Rifle->NeedsCycle(), TEXT("chamber ready again"));
		Check(FMath::IsNearlyEqual(DummyDamage(Target), Krag.GetTotal()), FString::Printf(TEXT("projectile hit for %.0f (got %.0f)"), Krag.GetTotal(), DummyDamage(Target)));
		// vaesen.combat.freefire: an empty rifle still fires (and works its bolt).
		if (UVaesenRangedWeaponItem* Emptied = Cast<UVaesenRangedWeaponItem>(Equipment->GetDrawnWeapon()))
		{
			Emptied->SetLoadedRounds(0, nullptr);
		}
		IConsoleManager::Get().FindConsoleVariable(TEXT("vaesen.combat.freefire"))->Set(1, ECVF_SetByCode);
		CasingsBefore = CountCasings();
		Tap(Attack);
		return 0.3f;
	} });
	Steps.Add({ FString(), [this, Equipment, ASC]()
	{
		Check(ASC->HasMatchingGameplayTag(VaesenTags::State_Cycling), TEXT("with free fire on, the empty rifle fired (and works its bolt)"));
		IConsoleManager::Get().FindConsoleVariable(TEXT("vaesen.combat.freefire"))->Set(0, ECVF_SetByCode);
		return 1.0f;
	} });
	Steps.Add({ FString(), [Equipment]()
	{
		Equipment->RequestSheathe();
		return 1.0f;
	} });

	// --- Bare hands, then the sword: stamina, block and parry ---
	// The punches step in (root motion): back to where he stood afterwards, as the steps after expect.
	const TSharedRef<FTransform> PunchedFrom = MakeShared<FTransform>();
	const TSharedRef<float> BeforePunch = MakeShared<float>(0.0f);
	const auto Punching = [this]()
	{
		const UAnimInstance* Anim = Fighter->GetMesh()->GetAnimInstance();
		const UAnimMontage* Montage = Anim ? Anim->GetCurrentActiveMontage() : nullptr;
		return Montage ? Montage->GetName() : FString(TEXT("none"));
	};
	Steps.Add({ TEXT("Punch"), [this, Tap, Attack, PunchedFrom]()
	{
		ResetAll();
		*PunchedFrom = Fighter->GetActorTransform();
		Target->SetActorLocation(Origin + FVector(110.0, 0.0, -10.0));
		Tap(Attack);
		return 0.2f;
	} });
	Steps.Add({ FString(), [this, Punching]()
	{
		Check(Punching() == TEXT("AM_1HM_Stab01_Mirrored_Fist"), FString::Printf(TEXT("left mouse, bare hands: a jab with the left (%s)"), *Punching()));
		Shot(TEXT("19a_Jab"));
		return 0.55f;
	} });
	// Again within the combo's window: the cross, with the right.
	Steps.Add({ FString(), [this, Tap, Attack, BeforePunch]()
	{
		Check(DummyDamage(Target) > 0.0f, FString::Printf(TEXT("the jab landed (%.0f)"), DummyDamage(Target)));
		*BeforePunch = DummyDamage(Target);
		Tap(Attack);
		return 0.2f;
	} });
	Steps.Add({ FString(), [this, Punching]()
	{
		Check(Punching() == TEXT("AM_1HM_Stab01_Fist"), FString::Printf(TEXT("and again: a cross with the right (%s)"), *Punching()));
		Shot(TEXT("19b_Cross"));
		return 0.9f;
	} });
	Steps.Add({ FString(), [this, Heavy, BeforePunch]()
	{
		Check(DummyDamage(Target) > *BeforePunch, FString::Printf(TEXT("the cross landed (%.0f)"), DummyDamage(Target) - *BeforePunch));
		*BeforePunch = DummyDamage(Target);
		Fighter->GetVaesenAbilitySystem()->ResetVitals();
		Press(Heavy);
		return 0.3f;
	} });
	Steps.Add({ FString(), [this, Heavy, Punching]()
	{
		Check(Punching() == TEXT("AM_1HM_Slash01_Fist"), FString::Printf(TEXT("Shift + left mouse, bare hands: a hook (%s)"), *Punching()));
		Shot(TEXT("19c_Hook"));
		Release(Heavy);
		return 1.0f;
	} });
	Steps.Add({ FString(), [this, ASC, AimOrBlock, PunchedFrom, BeforePunch]()
	{
		Check(DummyDamage(Target) > *BeforePunch, FString::Printf(TEXT("the hook landed (%.0f)"), DummyDamage(Target) - *BeforePunch));
		Fighter->SetActorTransform(*PunchedFrom);
		Fighter->GetCharacterMovement()->StopMovementImmediately();
		Target->GetVaesenAbilitySystem()->ResetVitals();
		// Parrying needs a weapon that can and the guard animation for it: the sword has one (the other one-handed weapons
		// borrow it); bare hands (no guard yet) and guns don't.
		Press(AimOrBlock);
		Check(!ASC->HasMatchingGameplayTag(VaesenTags::State_Blocking), TEXT("bare hands: no guard to raise yet, right mouse doesn't block"));
		Release(AimOrBlock);
		const auto CanParry = [this](const TCHAR* Weapon)
		{
			UClass* Class = LoadTestClass(*Path(Weapons, Weapon));
			const UVaesenWeaponItem* Item = Class ? Cast<UVaesenWeaponItem>(Class->GetDefaultObject()) : nullptr;
			return Item && Item->CanParry();
		};
		Check(CanParry(TEXT("BP_Weapon_OldSword")) && CanParry(TEXT("BP_Weapon_Dagger")) && CanParry(TEXT("BP_Weapon_HandAxe")) && CanParry(TEXT("BP_Weapon_Club")) && CanParry(TEXT("BP_Weapon_ChairLeg")) && !CanParry(TEXT("BP_Weapon_Revolver")) && CanParry(TEXT("BP_Weapon_KragRifle")),
			TEXT("parries with: the sword, dagger, hand axe, club and chair leg (the sword's guard), the rifle (held across the chest); not the revolver (too small)"));
		return 0.1f;
	} });
	Steps.Add({ TEXT("Sword"), [this, Tap, Holster]()
	{
		ResetAll();
		Check(GiveAndEquip(*Path(Weapons, TEXT("BP_Weapon_OldSword"))), TEXT("sword equipped (replaces the rifle)"));
		Tap(Holster);
		// The draw from the hip takes its montage's time.
		return 0.62f;
	} });
	Steps.Add({ FString(), [this]()
	{
		// The hand at the hilt in the sheath (the draw takes it about now).
		Shot(TEXT("0_DrawGrab"));
		return 1.2f;
	} });
	Steps.Add({ FString(), [this, Equipment, ASC, Tap, Attack]()
	{
		const UVaesenWeaponItem* Sword = Equipment->GetDrawnWeapon();
		Check(Sword && Sword->Category == EVaesenWeaponCategory::OneHandedSword, TEXT("sword drawn"));
		// The off hand is free, but the sword has only one-handed animations: one hand (V would take both). Its swing
		// costs what that grip's does.
		Check(Sword && Sword->IsHeldTwoHanded() == Sword->PrefersBothHands(), TEXT("the sword is held in its natural grip (one hand: no two-handed animations yet)"));
		const float Before = ASC->GetNumericAttribute(UVaesenAttributeSet::GetStaminaAttribute());
		Tap(Attack);
		FVaesenMeleeAttack Light;
		const UVaesenMeleeWeaponItem* Melee = Cast<UVaesenMeleeWeaponItem>(Sword);
		const float Cost = Melee && Melee->GetAttack(false, Light) ? Light.StaminaCost : 0.0f;
		Check(FMath::IsNearlyEqual(Before - ASC->GetNumericAttribute(UVaesenAttributeSet::GetStaminaAttribute()), Cost, 0.5f), FString::Printf(TEXT("light attack cost %.0f stamina"), Cost));
		return 1.2f;
	} });
	Steps.Add({ FString(), [this, Equipment]()
	{
		// The blade only reaches the dummy when an attack animation swings it; without one it's where the hand hangs.
		const UVaesenWeaponItem* Sword = Equipment->GetDrawnWeapon();
		const bool bHasAnimation = Sword && Sword->GetMontage(&FVaesenWeaponMontages::Attack) != nullptr;
		if (bHasAnimation)
		{
			Check(DummyDamage(Target) > 0.0f, FString::Printf(TEXT("swing hit the dummy (%.0f)"), DummyDamage(Target)));
		}
		else
		{
			Say(FString::Printf(TEXT("INFO  swing dealt %.0f (no attack montage yet: the blade stays where the hand hangs)"), DummyDamage(Target)), FColor::Yellow);
		}
		return 0.1f;
	} });
	// --- The sword's moves: a combo, a stab, the guard, a dodge (photographed with vaesen.combat.selftest.shots 1) ---
	const uint8 Dodge = static_cast<uint8>(EVaesenAbilityInput::Dodge);
	const TSharedRef<FVector> DodgeFrom = MakeShared<FVector>();
	const TSharedRef<FTransform> StandAt = MakeShared<FTransform>();
	const auto PlayingMontage = [this]()
	{
		const UAnimInstance* Anim = Fighter->GetMesh()->GetAnimInstance();
		const UAnimMontage* Montage = Anim ? Anim->GetCurrentActiveMontage() : nullptr;
		return Montage ? Montage->GetName() : FString(TEXT("none"));
	};
	Steps.Add({ TEXT("Sword moves"), [this, StandAt]()
	{
		ResetAll();
		*StandAt = Fighter->GetActorTransform();
		return 0.6f;
	} });
	Steps.Add({ FString(), [this]()
	{
		Shot(TEXT("1_SwordIdle"), TEXT("/Game/1HM_Sword_Attacks_Finishers/Animations/1HM_Idle/1HM_Idle_Standing.1HM_Idle_Standing"), 0.0f);
		const UVaesenAnimInstance* Anim = Cast<UVaesenAnimInstance>(Fighter->GetMesh()->GetAnimInstance());
		Check(Anim && Anim->IsRelaxed(), TEXT("standing with a sword drawn: the plain idle (not the fighting stance)"));
		return 0.3f;
	} });
	Steps.Add({ FString(), [Tap, Attack]() { Tap(Attack); return 0.32f; } });
	Steps.Add({ FString(), [this, PlayingMontage]()
	{
		Shot(TEXT("2_Slash01"), TEXT("/Game/1HM_Sword_Attacks_Finishers/Animations/1HM_Slash/1HM_Slash01.1HM_Slash01"), 0.32f);
		Check(PlayingMontage().Contains(TEXT("Slash01")), FString::Printf(TEXT("the first swing is the first slash (%s)"), *PlayingMontage()));
		Check(Fighter->HasAnyRootMotion(), TEXT("the swing moves the body by its animation (root motion), not by the input"));
		return 0.45f;
	} });
	Steps.Add({ FString(), [Tap, Attack]() { Tap(Attack); return 0.3f; } });
	Steps.Add({ FString(), [this, PlayingMontage]()
	{
		Shot(TEXT("3_Slash02"), TEXT("/Game/1HM_Sword_Attacks_Finishers/Animations/1HM_Slash/1HM_Slash02.1HM_Slash02"), 0.3f);
		Check(PlayingMontage().Contains(TEXT("Slash02")), FString::Printf(TEXT("attacking again soon after swings the next slash of the combo (%s)"), *PlayingMontage()));
		return 1.4f;
	} });
	Steps.Add({ FString(), [Tap, Heavy]() { Tap(Heavy); return 0.3f; } });
	Steps.Add({ FString(), [this, PlayingMontage]()
	{
		Shot(TEXT("4_Stab01"), TEXT("/Game/1HM_Sword_Attacks_Finishers/Animations/1HM_Stab/1HM_Stab01.1HM_Stab01"), 0.3f);
		Check(PlayingMontage().Contains(TEXT("Stab01")), FString::Printf(TEXT("the heavy attack stabs (%s)"), *PlayingMontage()));
		return 1.4f;
	} });
	Steps.Add({ FString(), [this, AimOrBlock]() { Press(AimOrBlock); return 0.6f; } });
	Steps.Add({ FString(), [this, AimOrBlock]()
	{
		Shot(TEXT("5_Guard"), nullptr, 0.0f, true);
		const UVaesenAnimInstance* Anim = Cast<UVaesenAnimInstance>(Fighter->GetMesh()->GetAnimInstance());
		// Facing ahead: the shoulders square to where he faces (the plain idle turns them a little, about 0.4; a fencer's
		// side-on stance is near 1), the plain stance, the blade raised.
		const FVector Shoulders = (Fighter->GetMesh()->GetSocketLocation(TEXT("clavicle_r")) - Fighter->GetMesh()->GetSocketLocation(TEXT("clavicle_l"))).GetSafeNormal();
		const float SideOn = FMath::Abs(FVector::DotProduct(Shoulders, Fighter->GetActorForwardVector()));
		Check(Anim && Anim->IsRelaxed() && Anim->GetGuardBlend() > 0.9f && SideOn < 0.5f,
			FString::Printf(TEXT("the sword guard faces ahead in the plain stance (guard %.2f, shoulders %.2f side-on)"), Anim ? Anim->GetGuardBlend() : 0.0f, SideOn));
		const FVector HandFromBody = Fighter->GetActorTransform().InverseTransformPosition(Fighter->GetMesh()->GetSocketLocation(TEXT("hand_r")));
		Say(FString::Printf(TEXT("INFO  sword guard: the hand %.0f cm ahead, %.0f to the right, %.0f up from the middle of the body"), HandFromBody.X, HandFromBody.Y, HandFromBody.Z), FColor::Yellow);
		Check(!Fighter->CanJump(), TEXT("guarding: can't jump"));
		return 0.1f;
	} });
	Steps.Add({ FString(), [this, AimOrBlock]()
	{
		Shot(TEXT("5b_GuardBehind"), nullptr, 0.0f, false, true);
		Release(AimOrBlock);
		return 0.5f;
	} });
	Steps.Add({ FString(), [this, Tap, Dodge, DodgeFrom]()
	{
		*DodgeFrom = Fighter->GetActorLocation();
		Tap(Dodge);
		Check(Fighter->GetVaesenAbilitySystem()->HasMatchingGameplayTag(VaesenTags::State_Dodging), TEXT("Left Alt dodges with a sword"));
		return 0.35f;
	} });
	Steps.Add({ FString(), [this]() { Shot(TEXT("6_DodgeBack"), TEXT("/Game/1HM_Sword_Attacks_Finishers/Animations/1HM_Evade/1HM_Evade_Back.1HM_Evade_Back"), 0.35f); return 1.0f; } });
	Steps.Add({ FString(), [this, DodgeFrom, StandAt]()
	{
		const float Moved = FVector::Dist2D(*DodgeFrom, Fighter->GetActorLocation());
		Check(Moved > 50.0f, FString::Printf(TEXT("the dodge carries the fighter (%.0f cm)"), Moved));
		Say(FString::Printf(TEXT("INFO  the swings carried the fighter %.0f cm (root motion)"), FVector::Dist2D(StandAt->GetLocation(), *DodgeFrom)), FColor::Yellow);
		// Back where he stood, facing as he did.
		Fighter->SetActorTransform(*StandAt);
		if (APlayerController* Viewer = ShotCamera ? Fighter->GetWorld()->GetFirstPlayerController() : nullptr)
		{
			Viewer->SetViewTarget(Viewer->GetPawn());
		}
		return 0.3f;
	} });

	// Running with the sword drawn (the plain run, the blade turned clear): steered away from the dummies for a moment.
	const TSharedRef<FTimerHandle> RunTimer = MakeShared<FTimerHandle>();
	Steps.Add({ FString(), [this, RunTimer, StandAt]()
	{
		*StandAt = Fighter->GetActorTransform();
		const FVector Away = -Fighter->GetActorForwardVector();
		Fighter->GetWorldTimerManager().SetTimer(*RunTimer, FTimerDelegate::CreateWeakLambda(Fighter.Get(), [Fighter = Fighter.Get(), Away]()
		{
			Fighter->AddMovementInput(Away);
		}), 0.01f, true);
		return 0.9f;
	} });
	Steps.Add({ FString(), [this]()
	{
		const UVaesenAnimInstance* Anim = Cast<UVaesenAnimInstance>(Fighter->GetMesh()->GetAnimInstance());
		Check(Anim && Anim->IsRelaxed(), FString::Printf(TEXT("running with the sword uses the plain run (%.0f cm/s)"), Fighter->GetVelocity().Size2D()));
		Shot(TEXT("8_Running"));
		return 0.25f;
	} });
	Steps.Add({ FString(), [this]() { Shot(TEXT("9_RunningFront"), nullptr, 0.0f, true); return 0.3f; } });
	Steps.Add({ FString(), [this, RunTimer, StandAt]()
	{
		Fighter->GetWorldTimerManager().ClearTimer(*RunTimer);
		Fighter->GetCharacterMovement()->StopMovementImmediately();
		Fighter->SetActorTransform(*StandAt);
		if (APlayerController* Viewer = ShotCamera ? Fighter->GetWorld()->GetFirstPlayerController() : nullptr)
		{
			Viewer->SetViewTarget(Viewer->GetPawn());
		}
		return 0.5f;
	} });

	// --- Target lock: onto the dummy ahead, squared up in the sword's fighting stance, and let go ---
	Steps.Add({ TEXT("Target lock"), [this]()
	{
		ResetAll();
		Fighter->ToggleTargetLock();
		Check(Fighter->GetLockTarget() != nullptr, FString::Printf(TEXT("locks onto the fighter ahead (%s)"), *GetNameSafe(Fighter->GetLockTarget())));
		Check(Fighter->WantsToFaceAim(), TEXT("locked: faces the target (strafes)"));
		Check(!Fighter->CanJump(), TEXT("locked: can't jump"));
		return 0.5f;
	} });
	Steps.Add({ FString(), [this]()
	{
		const UVaesenAnimInstance* Anim = Cast<UVaesenAnimInstance>(Fighter->GetMesh()->GetAnimInstance());
		Check(Anim && !Anim->IsRelaxed(), TEXT("locked: the sword's fighting stance"));
		Fighter->ToggleTargetLock();
		Check(!Fighter->IsTargetLocked() && !Fighter->WantsToFaceAim(), TEXT("pressed again: lets go"));
		Check(Fighter->CanJump(), TEXT("let go: can jump again"));
		return 0.3f;
	} });

	Steps.Add({ TEXT("Block and parry"), [this, ASC, Tap, AimOrBlock]()
	{
		ResetAll();
		Controller->SetControlRotation((Attacker->GetActorLocation() - Fighter->GetActorLocation()).Rotation());
		return 0.6f;
	} });
	Steps.Add({ FString(), [this, ASC, AimOrBlock]()
	{
		Press(AimOrBlock);
		Check(ASC->HasMatchingGameplayTag(VaesenTags::State_Blocking), TEXT("right mouse blocks with a sword"));
		FVaesenDamagePacket Swing;
		Swing.Entries.Emplace(VaesenTags::Damage_Slashing, 10.0f);
		const float Before = ASC->GetNumericAttribute(UVaesenAttributeSet::GetHealthAttribute());
		UVaesenCombatLibrary::ApplyDamagePacket(Attacker, Fighter, Swing, FHitResult(), nullptr);
		Check(FMath::IsNearlyEqual(ASC->GetNumericAttribute(UVaesenAttributeSet::GetHealthAttribute()), Before), TEXT("a hit right after pressing block is parried"));
		Check(Attacker->GetVaesenAbilitySystem()->HasMatchingGameplayTag(VaesenTags::State_Staggered), TEXT("the attacker is staggered"));
		return 0.5f;
	} });
	Steps.Add({ FString(), [this, ASC, Equipment, AimOrBlock]()
	{
		const UVaesenWeaponItem* Sword = Equipment->GetDrawnWeapon();
		const float DurabilityBefore = Sword ? Sword->GetDurability() : 0.0f;
		FVaesenDamagePacket Swing;
		Swing.Entries.Emplace(VaesenTags::Damage_Slashing, 10.0f);
		const float Before = ASC->GetNumericAttribute(UVaesenAttributeSet::GetHealthAttribute());
		UVaesenCombatLibrary::ApplyDamagePacket(Attacker, Fighter, Swing, FHitResult(), nullptr);
		const float Taken = Before - ASC->GetNumericAttribute(UVaesenAttributeSet::GetHealthAttribute());
		Check(Taken > 0.0f && Taken < 10.0f, FString::Printf(TEXT("later, a block reduces it (took %.1f of 10)"), Taken));
		Check(Sword && Sword->GetDurability() < DurabilityBefore, TEXT("blocking wore the sword"));
		const UVaesenAnimInstance* Anim = Cast<UVaesenAnimInstance>(Fighter->GetMesh()->GetAnimInstance());
		Check(Anim && Anim->WasGuardKnocked(0.1f), TEXT("the blow taken on the guard knocks the sword back"));
		Release(AimOrBlock);
		Equipment->RequestSheathe();
		return 2.0f;
	} });

	Steps.Add({ FString(), [this]()
	{
		Shot(TEXT("7_Sheathed"));
		// At the hip it hangs from the hilt, the blade down and back (not level, not straight down).
		const UVaesenWeaponItem* Sword = Fighter->GetEquipment()->GetWeaponInSlot(EVaesenEquipmentSlot::MainHand);
		const AVaesenWeaponActor* Sheathed = Sword ? Sword->GetWeaponActor() : nullptr;
		const float Below = Sheathed ? FMath::RadiansToDegrees(FMath::Asin(-Sheathed->GetActorForwardVector().Z)) : 0.0f;
		Check(Sheathed && !Sheathed->IsInHand() && Below > 35.0f && Below < 85.0f, FString::Printf(TEXT("the sheathed sword hangs at the hip (%.0f degrees below level; %s hangs %.0f; ticking %d)"), Below,
			Sword ? *Sword->SheathSocket.ToString() : TEXT("-"), Sword && UVaesenWeaponCategoryDefaults::Get()->FindSheathLocation(Sword->SheathSocket) ? UVaesenWeaponCategoryDefaults::Get()->FindSheathLocation(Sword->SheathSocket)->HangAngle : -1.0f,
			Sheathed && Sheathed->IsActorTickEnabled() ? 1 : 0));
		return 0.3f;
	} });

	Steps.Add({ FString(), [this]() { Shot(TEXT("7b_SheathedFront"), nullptr, 0.0f, true); return 0.3f; } });

	// Running with the sword sheathed (it rests against the leg as the legs come in under the body).
	Steps.Add({ FString(), [this, RunTimer, StandAt]()
	{
		*StandAt = Fighter->GetActorTransform();
		const FVector Away = -Fighter->GetActorForwardVector();
		Fighter->GetWorldTimerManager().SetTimer(*RunTimer, FTimerDelegate::CreateWeakLambda(Fighter.Get(), [Fighter = Fighter.Get(), Away]()
		{
			Fighter->AddMovementInput(Away);
		}), 0.01f, true);
		return 0.9f;
	} });
	Steps.Add({ FString(), [this]() { Shot(TEXT("10_RunningSheathedFront"), nullptr, 0.0f, true); return 0.2f; } });
	Steps.Add({ FString(), [this]() { Shot(TEXT("11_RunningSheathedFront"), nullptr, 0.0f, true); return 0.2f; } });
	Steps.Add({ FString(), [this, RunTimer, StandAt]()
	{
		Fighter->GetWorldTimerManager().ClearTimer(*RunTimer);
		Fighter->GetCharacterMovement()->StopMovementImmediately();
		Fighter->SetActorTransform(*StandAt);
		return 0.3f;
	} });

	// --- The hand axe guards as the sword does (in front of the chest, held procedurally) ---
	Steps.Add({ TEXT("Hand axe guard"), [this, Tap, Holster]()
	{
		ResetAll();
		Controller->SetControlRotation((Attacker->GetActorLocation() - Fighter->GetActorLocation()).Rotation());
		Check(GiveAndEquip(*Path(Weapons, TEXT("BP_Weapon_HandAxe"))), TEXT("hand axe equipped (replaces the sword)"));
		Tap(Holster);
		return 2.0f;
	} });
	Steps.Add({ FString(), [this, Equipment, ASC, AimOrBlock]()
	{
		const UVaesenWeaponItem* Axe = Equipment->GetDrawnWeapon();
		Check(Axe && Axe->Category == EVaesenWeaponCategory::OneHandedAxe, FString::Printf(TEXT("the hand axe is drawn (%s)"), *GetNameSafe(Axe)));
		Press(AimOrBlock);
		Check(ASC->HasMatchingGameplayTag(VaesenTags::State_Blocking), TEXT("right mouse raises the guard with the hand axe"));
		return 0.6f;
	} });
	Steps.Add({ FString(), [this, Equipment, ASC, AimOrBlock]()
	{
		Shot(TEXT("13_HandAxeGuard"), nullptr, 0.0f, true);
		const UVaesenAnimInstance* Anim = Cast<UVaesenAnimInstance>(Fighter->GetMesh()->GetAnimInstance());
		Check(Anim && ASC->HasMatchingGameplayTag(VaesenTags::State_Blocking) && Anim->GetGuardBlend() > 0.9f, TEXT("held: the guard stays up, the axe raised in front of the chest"));
		FVaesenDamagePacket Swing;
		Swing.Entries.Emplace(VaesenTags::Damage_Slashing, 10.0f);
		UVaesenCombatLibrary::ApplyDamagePacket(Attacker, Fighter, Swing, FHitResult(), nullptr);
		Check(Anim && Anim->WasGuardKnocked(0.1f), TEXT("a blow on the axe's guard knocks it back"));
		return 0.2f;
	} });
	Steps.Add({ FString(), [this, Equipment, AimOrBlock]()
	{
		Shot(TEXT("13b_HandAxeRecoil"), nullptr, 0.0f, true);
		Release(AimOrBlock);
		Equipment->RequestSheathe();
		return 2.0f;
	} });
	// The sword back in the main hand, sheathed, as the steps after expect; the axe out of the bag (G would throw it first).
	Steps.Add({ FString(), [this, Inventory]()
	{
		Check(GiveAndEquip(*Path(Weapons, TEXT("BP_Weapon_OldSword"))), TEXT("the sword back in the main hand"));
		if (UClass* Axe = LoadTestClass(*Path(Weapons, TEXT("BP_Weapon_HandAxe"))))
		{
			Inventory->RemoveItemsOfClass(Axe, 1);
		}
		return 0.5f;
	} });

	// --- Throwing a stone ---
	Steps.Add({ TEXT("Throw"), [this, Inventory]()
	{
		ResetAll();
		if (UClass* Stone = LoadTestClass(*Path(Throwables, TEXT("BP_Item_Stone"))))
		{
			Inventory->TryAddItemOfClass(Stone, 3);
			Target->SetActorLocation(Origin + FVector(300.0, 0.0, -10.0));
		}
		return 0.3f;
	} });
	Steps.Add({ FString(), [this, Inventory, ASC, Throw]()
	{
		UClass* Stone = LoadBlueprintClass(Path(Throwables, TEXT("BP_Item_Stone")));
		const int32 Before = Stone ? Inventory->GetItemCount(Stone) : 0;
		// Aim a little down, in the same frame as the release (AI controllers level their view every tick).
		Controller->SetControlRotation(FRotator(-10.0, 0.0, 0.0));
		Press(Throw);
		Check(ASC->HasMatchingGameplayTag(VaesenTags::State_Throwing), TEXT("G aims a throw"));
		Release(Throw);
		Check(Stone && Inventory->GetItemCount(Stone) == Before - 1, TEXT("one stone off the stack"));
		return 1.0f;
	} });
	Steps.Add({ FString(), [this]()
	{
		Check(DummyDamage(Target) > 0.0f, FString::Printf(TEXT("stone hit the dummy (%.0f)"), DummyDamage(Target)));
		return 8.5f;
	} });
	Steps.Add({ FString(), [this]()
	{
		int32 Stones = 0;
		for (TActorIterator<AVaesenPickup> It(World.Get()); It; ++It)
		{
			if (It->GetItem() && FVector::Dist(It->GetActorLocation(), Origin) < 2500.0f && It->GetItem()->CanBeThrown())
			{
				Stones++;
				Spawned.Add(*It);
			}
		}
		Check(Stones > 0, TEXT("the stone became a pickup where it landed"));
		return 0.1f;
	} });

	// --- Bow ---
	Steps.Add({ TEXT("Bow"), [this, Inventory, Tap, Holster]()
	{
		ResetAll();
		Target->SetActorLocation(Origin + FVector(500.0, 0.0, -10.0));
		Check(GiveAndEquip(*Path(Weapons, TEXT("BP_Weapon_HuntingBow"))), TEXT("bow equipped"));
		// On the back it lies flat: its thin side (X) into the back.
		const UVaesenWeaponItem* OnBack = Fighter->GetEquipment()->GetWeaponInSlot(EVaesenEquipmentSlot::MainHand);
		const AVaesenWeaponActor* Carried = OnBack ? OnBack->GetWeaponActor() : nullptr;
		const float Flat = Carried ? static_cast<float>(FMath::Abs(FVector::DotProduct(Carried->GetActorForwardVector(), Fighter->GetActorForwardVector()))) : 0.0f;
		Check(Carried && !Carried->IsInHand() && Flat > 0.8f, FString::Printf(TEXT("on the back the bow lies flat against it (%.2f)"), Flat));
		if (UClass* Arrows = LoadTestClass(*Path(Ammo, TEXT("BP_Ammo_Arrow"))))
		{
			Inventory->TryAddItemOfClass(Arrows, 5);
		}
		return 0.3f;
	} });
	Steps.Add({ FString(), [this, Tap, Holster]()
	{
		Shot(TEXT("15a_BowOnBack"), nullptr, 0.0f, false, true);
		Tap(Holster);
		return 1.2f;
	} });
	Steps.Add({ FString(), [this, Equipment]()
	{
		// Taken from the back into the left fist (the bow is on hand_l, not the right hand's weapon bone).
		Shot(TEXT("15_BowInHand"), nullptr, 0.0f, true);
		const UVaesenWeaponItem* Bow = Equipment->GetDrawnWeapon();
		const AVaesenWeaponActor* Actor = Bow ? Bow->GetWeaponActor() : nullptr;
		Check(Actor && Actor->IsInHand() && Actor->GetAttachParentSocketName() == TEXT("hand_l"),
			FString::Printf(TEXT("the bow is drawn into the left fist (on %s)"), Actor ? *Actor->GetAttachParentSocketName().ToString() : TEXT("-")));
		// Not nocked, the plain stance: it hangs at his side, the limbs nearly upright.
		const float Upright = Actor ? static_cast<float>(Actor->GetActorRightVector().Z) : 0.0f;
		Check(Upright > 0.8f, FString::Printf(TEXT("carried in the plain stance, the bow hangs upright at his side (limbs %.2f up)"), Upright));
		const float StringBack = Actor ? static_cast<float>(-FVector::DotProduct(Actor->GetActorUpVector(), Fighter->GetActorForwardVector())) : 0.0f;
		Check(StringBack > 0.8f, FString::Printf(TEXT("its string to the back, its face forward (%.2f)"), StringBack));
		return 0.1f;
	} });
	// The arrow on the string (hidden when there's none), and how high the bow hand is above the pelvis.
	const auto NockedArrow = [Equipment]() -> const UStaticMeshComponent*
	{
		const AVaesenWeaponActor* Bow = Equipment->GetDrawnWeapon() ? Equipment->GetDrawnWeapon()->GetWeaponActor() : nullptr;
		for (UActorComponent* Component : Bow ? Bow->GetComponents().Array() : TArray<UActorComponent*>())
		{
			if (Component->GetFName() == TEXT("NockedArrow"))
			{
				return Cast<UStaticMeshComponent>(Component);
			}
		}
		return nullptr;
	};
	const auto BowHandUp = [this]()
	{
		const USkeletalMeshComponent* Body = Fighter->GetMesh();
		return static_cast<float>(Body->GetSocketLocation(TEXT("hand_l")).Z - Body->GetSocketLocation(TEXT("pelvis")).Z);
	};
	// Right mouse raises the bow and aims, with no arrow yet (none taken from the quiver).
	Steps.Add({ FString(), [this, AimOrBlock]() { Press(AimOrBlock); return 0.8f; } });
	Steps.Add({ FString(), [this, ASC, NockedArrow, BowHandUp]()
	{
		Check(ASC->HasMatchingGameplayTag(VaesenTags::State_Aiming) && BowHandUp() > 35.0f,
			FString::Printf(TEXT("right mouse raises the bow (the bow hand %.0f cm above the pelvis)"), BowHandUp()));
		const UStaticMeshComponent* Nocked = NockedArrow();
		Check(Nocked && Nocked->bHiddenInGame, TEXT("but there's no arrow on the string yet"));
		Shot(TEXT("15a2_BowRaisedNoArrow"), nullptr, 0.0f, true);
		return 0.1f;
	} });
	Steps.Add({ FString(), [this, ASC, Attack]()
	{
		Press(Attack);
		Check(ASC->HasMatchingGameplayTag(VaesenTags::State_DrawingBow), TEXT("aiming, left mouse nocks and draws"));
		return 0.6f;
	} });
	Steps.Add({ FString(), [this]()
	{
		Shot(TEXT("15b_BowNocking"), nullptr, 0.0f, true);
		return 1.0f;
	} });
	Steps.Add({ FString(), [this, Equipment]()
	{
		// At full draw: slow, no jumping, the arrow on the string in the drawing hand.
		Shot(TEXT("15c_BowDrawn"), nullptr, 0.0f, true);
		const float Speed = Fighter->GetCharacterMovement()->MaxWalkSpeed;
		Check(!Fighter->CanJump() && Speed < 200.0f, FString::Printf(TEXT("nocked: can't jump, walks slowly (%.0f cm/s)"), Speed));
		const AVaesenRangedWeaponActor* Bow = Cast<AVaesenRangedWeaponActor>(Equipment->GetDrawnWeapon() ? Equipment->GetDrawnWeapon()->GetWeaponActor() : nullptr);
		const UStaticMeshComponent* Nocked = Bow ? Bow->FindComponentByClass<UStaticMeshComponent>() : nullptr;
		for (UActorComponent* Component : Bow ? Bow->GetComponents().Array() : TArray<UActorComponent*>())
		{
			if (Component->GetFName() == TEXT("NockedArrow"))
			{
				Nocked = Cast<UStaticMeshComponent>(Component);
			}
		}
		const float FromHand = Nocked ? FVector::Dist(Nocked->GetComponentLocation(), Fighter->GetMesh()->GetSocketLocation(TEXT("hand_r"))) : -1.0f;
		Check(Nocked && !Nocked->bHiddenInGame && FromHand < 20.0f,
			FString::Printf(TEXT("the arrow is on the string, in the drawing hand (%.0f cm from it)"), FromHand));
		return 0.1f;
	} });
	Steps.Add({ FString(), [this]() { Shot(TEXT("15d_BowDrawnSide")); return 0.1f; } });
	Steps.Add({ FString(), [this, Attack]()
	{
		Release(Attack);
		return 1.0f;
	} });
	const FVaesenDamagePacket Arrow = AmmoDamage(TEXT("BP_Ammo_Arrow"));
	Steps.Add({ FString(), [this, Arrow, Equipment, AimOrBlock]()
	{
		Release(AimOrBlock);
		Check(DummyDamage(Target) > 0.0f, FString::Printf(TEXT("arrow at full draw hit (%.0f, ammo says %.0f)"), DummyDamage(Target), Arrow.GetTotal()));
		// What flew and stuck is the arrow itself, not a placeholder: stuck, it's a pickup showing it, near the target.
		FString Stuck = TEXT("-");
		for (TActorIterator<AVaesenPickup> It(World.Get()); It; ++It)
		{
			const UStaticMeshComponent* Shown = It->FindComponentByClass<UStaticMeshComponent>();
			if (Shown && FVector::Dist(It->GetActorLocation(), Target->GetActorLocation()) < 150.0f)
			{
				Stuck = GetNameSafe(Shown->GetStaticMesh());
			}
		}
		Check(Stuck == TEXT("SM_Arrow_01"), FString::Printf(TEXT("the arrow flies and sticks as an arrow (%s)"), *Stuck));
		Shot(TEXT("15e_ArrowStuck"), nullptr, 0.0f, true);
		return 0.5f;
	} });
	// Left mouse without aiming: nocked with the bow held low in front, the arrow on the string; he walks where he goes.
	const TSharedRef<float> BeforeLow = MakeShared<float>(0.0f);
	const auto FaceTarget = [this]()
	{
		const FRotator Toward(0.0, (Target->GetActorLocation() - Fighter->GetActorLocation()).Rotation().Yaw, 0.0);
		Fighter->SetActorRotation(Toward);
		Controller->SetControlRotation(Toward);
	};
	Steps.Add({ FString(), [this, Attack, BeforeLow, FaceTarget]()
	{
		Target->GetVaesenAbilitySystem()->ResetVitals();
		*BeforeLow = DummyDamage(Target);
		FaceTarget();
		Press(Attack);
		return 1.4f;
	} });
	Steps.Add({ FString(), [this, ASC, NockedArrow, BowHandUp]()
	{
		const UStaticMeshComponent* Nocked = NockedArrow();
		const float FromHand = Nocked ? FVector::Dist(Nocked->GetComponentLocation(), Fighter->GetMesh()->GetSocketLocation(TEXT("hand_r"))) : -1.0f;
		Check(ASC->HasMatchingGameplayTag(VaesenTags::State_DrawingBow) && !ASC->HasMatchingGameplayTag(VaesenTags::State_Aiming) && BowHandUp() < 30.0f,
			FString::Printf(TEXT("left mouse without aiming: nocked, the bow held low (the bow hand %.0f cm above the pelvis)"), BowHandUp()));
		// The arrow mesh lies along its Y from the nock.
		const FVector Along = Nocked ? Nocked->GetComponentTransform().GetUnitAxis(EAxis::Y) : FVector::ZeroVector;
		const float Ahead = static_cast<float>(FVector::DotProduct(Along, Fighter->GetActorForwardVector()));
		const UAnimInstance* Anim = Fighter->GetMesh()->GetAnimInstance();
		Check(Nocked && !Nocked->bHiddenInGame && FromHand < 25.0f && Ahead > 0.6f,
			FString::Printf(TEXT("held low, the arrow's on the string (%.0f cm from the drawing hand), pointing ahead (%.2f; down %.0f degrees; montage %s)"), FromHand, Ahead,
				FMath::RadiansToDegrees(FMath::Asin(FMath::Clamp(-Along.Z, -1.0, 1.0))), *GetNameSafe(Anim ? Anim->GetCurrentActiveMontage() : nullptr)));
		Check(Fighter->GetCharacterMovement()->bOrientRotationToMovement && !Fighter->CanJump(),
			TEXT("held low, he turns where he walks (not to the camera), and can't jump"));
		const float FullSpeed = Fighter->GetClass()->GetDefaultObject<ACharacter>()->GetCharacterMovement()->MaxWalkSpeed;
		Check(FMath::IsNearlyEqual(Fighter->GetCharacterMovement()->MaxWalkSpeed, FullSpeed, 1.0f),
			FString::Printf(TEXT("held low, he moves at full speed (%.0f of %.0f)"), Fighter->GetCharacterMovement()->MaxWalkSpeed, FullSpeed));
		Shot(TEXT("15f_BowNockedLow"), nullptr, 0.0f, true);
		return 0.1f;
	} });
	Steps.Add({ FString(), [this]() { Shot(TEXT("15f2_BowNockedLowSide")); return 0.1f; } });
	// Aiming with the arrow already on: the bow comes up, nocked; letting go of the aim lowers it again.
	Steps.Add({ FString(), [this, AimOrBlock]() { Press(AimOrBlock); return 0.7f; } });
	Steps.Add({ FString(), [this, AimOrBlock, NockedArrow, BowHandUp]()
	{
		const UStaticMeshComponent* Nocked = NockedArrow();
		Check(BowHandUp() > 35.0f && Nocked && !Nocked->bHiddenInGame,
			FString::Printf(TEXT("nocked low, right mouse raises it with the arrow on (the bow hand %.0f cm up)"), BowHandUp()));
		Check(Fighter->GetCharacterMovement()->MaxWalkSpeed < Fighter->GetClass()->GetDefaultObject<ACharacter>()->GetCharacterMovement()->MaxWalkSpeed * 0.5f,
			FString::Printf(TEXT("aiming it, he slows (%.0f)"), Fighter->GetCharacterMovement()->MaxWalkSpeed));
		Shot(TEXT("15g_BowNockedRaised"), nullptr, 0.0f, true);
		Release(AimOrBlock);
		return 0.7f;
	} });
	Steps.Add({ FString(), [this, Attack, NockedArrow, BowHandUp, FaceTarget]()
	{
		const UStaticMeshComponent* Nocked = NockedArrow();
		Check(BowHandUp() < 30.0f && Nocked && !Nocked->bHiddenInGame,
			FString::Printf(TEXT("letting go of the aim lowers it again, still nocked (%.0f cm up)"), BowHandUp()));
		// Let go: up level, straight ahead.
		FaceTarget();
		Release(Attack);
		return 0.12f;
	} });
	Steps.Add({ FString(), [this]() { Shot(TEXT("15h_BowLowShotRaising"), nullptr, 0.0f, true); return 1.2f; } });
	Steps.Add({ FString(), [this, BeforeLow]()
	{
		Check(DummyDamage(Target) > *BeforeLow, FString::Printf(TEXT("let go from low: the bow comes up and the arrow flies straight ahead, it hits (%.0f)"),
			DummyDamage(Target) - *BeforeLow));
		return 0.5f;
	} });
	// A click (let go at once) still shoots: nocked, drawn half way, loosed (from low, straight ahead).
	const TSharedRef<float> BeforeClick = MakeShared<float>(0.0f);
	Steps.Add({ FString(), [this, Attack, BeforeClick, FaceTarget]()
	{
		Target->GetVaesenAbilitySystem()->ResetVitals();
		*BeforeClick = DummyDamage(Target);
		FaceTarget();
		Press(Attack);
		return 0.1f;
	} });
	Steps.Add({ FString(), [this, Attack]() { Release(Attack); return 1.6f; } });
	Steps.Add({ FString(), [this, BeforeClick]()
	{
		Check(DummyDamage(Target) > *BeforeClick, FString::Printf(TEXT("a click shoots too: drawn half way and loosed, it hits (%.0f)"), DummyDamage(Target) - *BeforeClick));
		return 0.5f;
	} });
	// Its sounds: off the back, nocked and drawn, let go.
	Steps.Add({ FString(), [this]()
	{
		const UVaesenWeaponItem* Bow = Fighter->GetEquipment()->GetDrawnWeapon();
		Check(Bow && Bow->GetSound(EVaesenWeaponSound::Draw) && Bow->GetSound(EVaesenWeaponSound::BowNock) && Bow->GetSound(EVaesenWeaponSound::BowRelease),
			TEXT("the bow has its sounds: taken from the back, nocked and drawn, let go"));
		return 0.1f;
	} });
	// Shift + left mouse: struck with the bow (the sword's slash, mirrored into the bow hand), close up.
	const TSharedRef<float> BeforeBash = MakeShared<float>(0.0f);
	Steps.Add({ FString(), [this, BeforeBash, FaceTarget]()
	{
		Target->SetActorLocation(Fighter->GetActorLocation() + Fighter->GetActorForwardVector() * 110.0f + FVector(0.0, 0.0, -10.0));
		Target->GetVaesenAbilitySystem()->ResetVitals();
		*BeforeBash = DummyDamage(Target);
		FaceTarget();
		Press(static_cast<uint8>(EVaesenAbilityInput::HeavyAttack));
		return 0.3f;
	} });
	Steps.Add({ FString(), [this]()
	{
		const UAnimInstance* Anim = Fighter->GetMesh()->GetAnimInstance();
		const UAnimMontage* Swing = Anim ? Anim->GetCurrentActiveMontage() : nullptr;
		Check(Swing && Swing->GetName() == TEXT("AM_Bow_Bash"), FString::Printf(TEXT("Shift + left mouse swings the bow (%s)"), *GetNameSafe(Swing)));
		Shot(TEXT("15i_BowStrike"));
		Release(static_cast<uint8>(EVaesenAbilityInput::HeavyAttack));
		return 1.2f;
	} });
	Steps.Add({ FString(), [this, BeforeBash]()
	{
		Check(DummyDamage(Target) > *BeforeBash, FString::Printf(TEXT("the bow strikes the dummy (%.0f)"), DummyDamage(Target) - *BeforeBash));
		return 0.3f;
	} });
	// As a player shoots it: the player controller and its third-person camera aim (not the AI's eyes).
	const TSharedRef<TWeakObjectPtr<APawn>> PlayerPawn = MakeShared<TWeakObjectPtr<APawn>>();
	const TSharedRef<float> DamageBefore = MakeShared<float>(0.0f);
	Steps.Add({ FString(), [this, PlayerPawn, DamageBefore]()
	{
		APlayerController* Player = World->GetFirstPlayerController();
		if (!Player)
		{
			Say(TEXT("INFO  no player controller: the bow isn't shot as a player"), FColor::Yellow);
			return 0.1f;
		}
		// The target well out (20 m), so the arrow is seen on its way.
		Target->SetActorLocation(Origin + FVector(2000.0, 0.0, -10.0));
		*PlayerPawn = Player->GetPawn();
		Target->GetVaesenAbilitySystem()->ResetVitals();
		*DamageBefore = DummyDamage(Target);
		Controller->UnPossess();
		Player->Possess(Fighter);
		Player->SetViewTarget(Fighter);
		Player->SetControlRotation((Target->GetActorLocation() + FVector(0.0, 0.0, 40.0) - Fighter->GetActorLocation()).Rotation());
		return 0.5f;
	} });
	Steps.Add({ FString(), [this, Attack]()
	{
		// The crosshair (the camera's view) on the target.
		if (APlayerController* Player = World->GetFirstPlayerController(); Player && Player->PlayerCameraManager)
		{
			// An arrow falls: a little above it at 20 m (about 3 degrees, at 45 m/s).
			FRotator Aim = (Target->GetActorLocation() + FVector(0.0, 0.0, 30.0) - Player->PlayerCameraManager->GetCameraLocation()).Rotation();
			Aim.Pitch += 3.0;
			Player->SetControlRotation(Aim);
		}
		// The mouse buttons themselves, through the player controller (its mappings and triggers): right to aim, then
		// left to nock and draw.
		if (APlayerController* Player = World->GetFirstPlayerController())
		{
			Player->InputKey(FInputKeyEventArgs::CreateSimulated(EKeys::RightMouseButton, IE_Pressed, 1.0f));
		}
		return 0.4f;
	} });
	Steps.Add({ FString(), [this]()
	{
		if (APlayerController* Player = World->GetFirstPlayerController())
		{
			Player->InputKey(FInputKeyEventArgs::CreateSimulated(EKeys::LeftMouseButton, IE_Pressed, 1.0f));
		}
		return 1.6f;
	} });
	Steps.Add({ FString(), [this]()
	{
		if (APlayerController* Player = World->GetFirstPlayerController())
		{
			Player->InputKey(FInputKeyEventArgs::CreateSimulated(EKeys::LeftMouseButton, IE_Released, 0.0f));
		}
		return 0.1f;
	} });
	Steps.Add({ FString(), [this]()
	{
		// In flight: the arrow with its faint streak behind it.
		Shot(TEXT("16_ArrowLeaving"));
		bool bStreak = false;
		for (TActorIterator<AVaesenProjectile> It(World.Get()); It; ++It)
		{
			for (UActorComponent* Component : It->GetComponents())
			{
				const UStaticMeshComponent* Part = Cast<UStaticMeshComponent>(Component);
				bStreak |= Part && Part->GetFName() == TEXT("Streak") && Part->IsVisible();
			}
		}
		Check(bStreak, TEXT("the arrow in flight trails a faint streak"));
		return 0.15f;
	} });
	Steps.Add({ FString(), [this]() { Shot(TEXT("16b_ArrowFlying")); return 1.2f; } });
	Steps.Add({ FString(), [this]()
	{
		// The aim let go too (while still the player's: its input stops the aim).
		if (APlayerController* Player = World->GetFirstPlayerController())
		{
			Player->InputKey(FInputKeyEventArgs::CreateSimulated(EKeys::RightMouseButton, IE_Released, 0.0f));
		}
		return 0.3f;
	} });
	Steps.Add({ FString(), [this, PlayerPawn, DamageBefore]()
	{
		APlayerController* Player = World->GetFirstPlayerController();
		if (Player && Player->GetPawn() == Fighter)
		{
			Check(DummyDamage(Target) > *DamageBefore, FString::Printf(TEXT("shot as a player (the camera's aim), the arrow hits (%.0f more)"), DummyDamage(Target) - *DamageBefore));
			Player->UnPossess();
			if (APawn* Original = PlayerPawn->Get())
			{
				Player->Possess(Original);
			}
			Controller->Possess(Fighter);
			Controller->SetControlRotation(FRotator::ZeroRotator);
			Target->SetActorLocation(Origin + FVector(500.0, 0.0, -10.0));
		}
		return 0.3f;
	} });
	// The bow guards too (Ctrl + right mouse): across the chest, the limbs to his left, both hands on it.
	Steps.Add({ FString(), [this, ASC, RangedGuard]()
	{
		Controller->SetControlRotation((Attacker->GetActorLocation() - Fighter->GetActorLocation()).Rotation());
		Press(RangedGuard);
		Check(ASC->HasMatchingGameplayTag(VaesenTags::State_Blocking), TEXT("Ctrl + right mouse: the bow guards"));
		return 0.6f;
	} });
	Steps.Add({ FString(), [this, Equipment, RangedGuard]()
	{
		Shot(TEXT("14_BowGuard"), nullptr, 0.0f, true);
		const AVaesenWeaponActor* Bow = Equipment->GetDrawnWeapon() ? Equipment->GetDrawnWeapon()->GetWeaponActor() : nullptr;
		const float Across = Bow ? FVector::DotProduct(Bow->GetActorRightVector(), -Fighter->GetActorRightVector()) : 0.0f;
		Check(Across > 0.6f, FString::Printf(TEXT("the bow held across the chest (limbs %.2f to his left)"), Across));
		Release(RangedGuard);
		Equipment->RequestSheathe();
		return 1.0f;
	} });

	// --- Crossbow ---
	// Its string's two halves and the bolt on the rail (the weapon actor's own parts).
	const auto CrossbowPart = [Equipment](const TCHAR* Name) -> const UStaticMeshComponent*
	{
		const AVaesenWeaponActor* Crossbow = Equipment->GetDrawnWeapon() ? Equipment->GetDrawnWeapon()->GetWeaponActor() : nullptr;
		for (UActorComponent* Component : Crossbow ? Crossbow->GetComponents().Array() : TArray<UActorComponent*>())
		{
			if (Component->GetFName() == Name)
			{
				return Cast<UStaticMeshComponent>(Component);
			}
		}
		return nullptr;
	};
	// How far along the stock the string's held: its halves' middle (at rest about 26 cm ahead of the latch, spanned about 13).
	const auto StringAt = [CrossbowPart]()
	{
		const UStaticMeshComponent* Half = CrossbowPart(TEXT("StringLeft"));
		return Half && Half->IsVisible() ? static_cast<float>(Half->GetRelativeLocation().X) : -100.0f;
	};
	Steps.Add({ TEXT("Crossbow"), [this, Inventory, Tap, Holster]()
	{
		ResetAll();
		Target->SetActorLocation(Origin + FVector(500.0, 0.0, -10.0));
		Check(GiveAndEquip(*Path(Weapons, TEXT("BP_Weapon_Crossbow"))), TEXT("crossbow equipped"));
		if (UClass* Bolts = LoadTestClass(*Path(Ammo, TEXT("BP_Ammo_CrossbowBolt"))))
		{
			Inventory->TryAddItemOfClass(Bolts, 3);
		}
		Tap(Holster);
		return 1.4f;
	} });
	Steps.Add({ FString(), [this, Equipment, Tap, Attack, Reload, CrossbowPart, StringAt]()
	{
		const UVaesenRangedWeaponItem* Crossbow = Cast<UVaesenRangedWeaponItem>(Equipment->GetDrawnWeapon());
		Check(Crossbow && Crossbow->Category == EVaesenWeaponCategory::Crossbow && Crossbow->GetLoadedRounds() == 0, TEXT("H drew the crossbow, not loaded"));
		const UStaticMeshComponent* Bolt = CrossbowPart(TEXT("LoadedBolt"));
		Check(Bolt && Bolt->bHiddenInGame && StringAt() > 20.0f, FString::Printf(TEXT("not loaded: no bolt on the rail, the string at rest (%.0f cm ahead of the latch)"), StringAt()));
		Check(Crossbow && Crossbow->GetSound(EVaesenWeaponSound::Fire) && Crossbow->GetSound(EVaesenWeaponSound::ReloadOpen) && Crossbow->GetSound(EVaesenWeaponSound::ReloadInsert),
			TEXT("the crossbow has its sounds: the string hauled back, the latch, the shot"));
		Shot(TEXT("17a_CrossbowUnloaded"), nullptr, 0.0f, true);
		// Fired empty: nothing. Then loaded (R).
		Tap(Attack);
		Tap(Reload);
		return Crossbow ? Crossbow->ReloadTime * 0.45f : 0.1f;
	} });
	Steps.Add({ FString(), [this, Equipment, ASC, StringAt]()
	{
		const UVaesenRangedWeaponItem* Crossbow = Cast<UVaesenRangedWeaponItem>(Equipment->GetDrawnWeapon());
		Check(ASC->HasMatchingGameplayTag(VaesenTags::State_Reloading) && StringAt() < 22.0f && StringAt() > 14.0f,
			FString::Printf(TEXT("loading: the string on its way back (%.0f cm ahead of the latch)"), StringAt()));
		// The left hand hauls it (the string doesn't move by itself).
		const AVaesenRangedWeaponActor* Actor = Crossbow ? Cast<AVaesenRangedWeaponActor>(Crossbow->GetWeaponActor()) : nullptr;
		FTransform Haul;
		const bool bHauled = Actor && Actor->GetStringHaul(Haul);
		const float HandOff = bHauled ? static_cast<float>(FVector::Dist(Haul.GetLocation(), Fighter->GetMesh()->GetSocketLocation(TEXT("hand_l")))) : -1.0f;
		Check(bHauled && HandOff < 14.0f, FString::Printf(TEXT("the left hand hauls the string back (the hand %.0f cm from where it's held)"), HandOff));
		Shot(TEXT("17b_CrossbowSpanning"), nullptr, 0.0f, true);
		return Crossbow ? Crossbow->ReloadTime * 0.55f + 0.4f : 0.1f;
	} });
	const TSharedRef<float> BeforeBolt = MakeShared<float>(0.0f);
	Steps.Add({ FString(), [this, Equipment, AimOrBlock, CrossbowPart, StringAt, FaceTarget]()
	{
		const UVaesenRangedWeaponItem* Crossbow = Cast<UVaesenRangedWeaponItem>(Equipment->GetDrawnWeapon());
		const UStaticMeshComponent* Bolt = CrossbowPart(TEXT("LoadedBolt"));
		Check(Crossbow && Crossbow->GetLoadedRounds() == 1, FString::Printf(TEXT("loaded after %.1f s"), Crossbow ? Crossbow->ReloadTime : 0.0f));
		// The bolt along the stock, its point ahead.
		const AVaesenWeaponActor* Actor = Crossbow ? Crossbow->GetWeaponActor() : nullptr;
		const float Along = Bolt && Actor ? static_cast<float>(FVector::DotProduct(Bolt->GetComponentTransform().GetUnitAxis(EAxis::Y), Actor->GetActorForwardVector())) : 0.0f;
		Check(Bolt && !Bolt->bHiddenInGame && Along > 0.95f && StringAt() < 14.0f,
			FString::Printf(TEXT("loaded: the bolt on the rail (%.2f along the stock), the string held at the latch (%.0f cm ahead of it)"), Along, StringAt()));
		Shot(TEXT("17c_CrossbowLoaded"), nullptr, 0.0f, true);
		FaceTarget();
		Press(AimOrBlock);
		return 0.8f;
	} });
	Steps.Add({ FString(), [this]() { Shot(TEXT("17d_CrossbowAimed")); return 0.1f; } });
	Steps.Add({ FString(), [this, Tap, Attack, BeforeBolt, FaceTarget]()
	{
		Target->GetVaesenAbilitySystem()->ResetVitals();
		*BeforeBolt = DummyDamage(Target);
		FaceTarget();
		// It shoots as the trigger's pressed (a bow shoots as the string's let go).
		Press(Attack);
		return 0.1f;
	} });
	Steps.Add({ FString(), [this, Equipment, Attack, CrossbowPart, StringAt]()
	{
		const UVaesenRangedWeaponItem* Crossbow = Cast<UVaesenRangedWeaponItem>(Equipment->GetDrawnWeapon());
		const UStaticMeshComponent* Bolt = CrossbowPart(TEXT("LoadedBolt"));
		Check(Crossbow && Crossbow->GetLoadedRounds() == 0 && Bolt && Bolt->bHiddenInGame && StringAt() > 20.0f,
			FString::Printf(TEXT("the trigger pressed: shot at once, the bolt gone from the rail, the string at rest (%.0f cm)"), StringAt()));
		Release(Attack);
		return 0.9f;
	} });
	Steps.Add({ FString(), [this, Equipment, AimOrBlock, BeforeBolt]()
	{
		Check(DummyDamage(Target) > *BeforeBolt, FString::Printf(TEXT("the bolt hits the dummy (%.0f)"), DummyDamage(Target) - *BeforeBolt));
		Shot(TEXT("17e_CrossbowShot"), nullptr, 0.0f, true);
		Release(AimOrBlock);
		Equipment->RequestSheathe();
		return 1.0f;
	} });

	// --- Hand axe, club, dagger: the sword pack's swings, each its own choice and pace ---
	struct FOneHanded
	{
		const TCHAR* Title; const TCHAR* Item; EVaesenWeaponCategory Category; EVaesenEquipmentSlot Slot;
		const TCHAR* Light; const TCHAR* Heavy; float LightRate; float HeavyRate; float Distance; const TCHAR* LightShot; const TCHAR* HeavyShot;
	};
	static const FOneHanded OneHanded[] = {
		{ TEXT("Hand axe attacks"), TEXT("BP_Weapon_HandAxe"), EVaesenWeaponCategory::OneHandedAxe, EVaesenEquipmentSlot::MainHand,
			TEXT("AM_1HM_Slash02"), TEXT("AM_1HM_Slash03_Heavy"), 1.0f, 0.85f, 100.0f, TEXT("18a_AxeChop"), TEXT("18b_AxeOverhead") },
		{ TEXT("Club attacks"), TEXT("BP_Weapon_Club"), EVaesenWeaponCategory::Club, EVaesenEquipmentSlot::MainHand,
			TEXT("AM_1HM_Slash01"), TEXT("AM_1HM_Slash03_Heavy"), 0.95f, 0.8f, 100.0f, TEXT("18c_ClubSwing"), TEXT("18d_ClubOverhead") },
		{ TEXT("Warhammer attacks"), TEXT("BP_Weapon_Warhammer"), EVaesenWeaponCategory::Warhammer, EVaesenEquipmentSlot::MainHand,
			TEXT("AM_1HM_Slash02"), TEXT("AM_1HM_Slash03_Heavy"), 0.85f, 0.75f, 120.0f, TEXT("18g_WarhammerSwing"), TEXT("18h_WarhammerOverhead") },
		{ TEXT("Chair leg attacks"), TEXT("BP_Weapon_ChairLeg"), EVaesenWeaponCategory::Improvised, EVaesenEquipmentSlot::MainHand,
			TEXT("AM_1HM_Slash01"), TEXT("AM_1HM_Slash03_Heavy"), 1.05f, 0.9f, 100.0f, TEXT("18i_ChairLegSwing"), TEXT("18j_ChairLegOverhead") },
		{ TEXT("Dagger attacks"), TEXT("BP_Weapon_Dagger"), EVaesenWeaponCategory::Dagger, EVaesenEquipmentSlot::Sidearm,
			TEXT("AM_1HM_Stab01_Quick"), TEXT("AM_1HM_Stab02"), 1.3f, 1.0f, 100.0f, TEXT("18e_DaggerThrust"), TEXT("18f_DaggerStabDown") },
	};
	const TSharedRef<float> BeforeSwing = MakeShared<float>(0.0f);
	for (const FOneHanded& Kind : OneHanded)
	{
		const FOneHanded* K = &Kind;
		Steps.Add({ Kind.Title, [this, K, Equipment, Inventory, Tap, Holster]()
		{
			ResetAll();
			// The dagger is a sidearm: drawn when the main hand has nothing.
			if (K->Slot == EVaesenEquipmentSlot::Sidearm)
			{
				Equipment->UnequipToInventory(EVaesenEquipmentSlot::MainHand, Inventory);
			}
			Check(GiveAndEquip(*Path(Weapons, K->Item)), FString::Printf(TEXT("%s equipped"), K->Item));
			Tap(Holster);
			return 2.0f;
		} });
		Steps.Add({ FString(), [this, K, Equipment, Tap, Attack, BeforeSwing]()
		{
			const UVaesenMeleeWeaponItem* Weapon = Cast<UVaesenMeleeWeaponItem>(Equipment->GetDrawnWeapon());
			Check(Weapon && Weapon->Category == K->Category, FString::Printf(TEXT("%s drawn (%s)"), K->Item, *GetNameSafe(Weapon)));
			FVaesenMeleeAttack Light, HeavyAttack;
			const bool bAttacks = Weapon && Weapon->GetAttack(false, Light) && Weapon->GetAttack(true, HeavyAttack);
			Check(bAttacks && FMath::IsNearlyEqual(Light.PlayRate, K->LightRate, 0.01f) && FMath::IsNearlyEqual(HeavyAttack.PlayRate, K->HeavyRate, 0.01f),
				FString::Printf(TEXT("its own pace: light at %.2f, heavy at %.2f of the sword's"), Light.PlayRate, HeavyAttack.PlayRate));
			Check(Weapon && Weapon->GetSound(EVaesenWeaponSound::SwingLight) && Weapon->GetSound(EVaesenWeaponSound::SwingHeavy) && Weapon->GetSound(EVaesenWeaponSound::Block),
				TEXT("it has its sounds: the swings, a blow on its guard"));
			Target->SetActorLocation(Fighter->GetActorLocation() + Fighter->GetActorForwardVector() * K->Distance + FVector(0.0, 0.0, -10.0));
			Target->GetVaesenAbilitySystem()->ResetVitals();
			*BeforeSwing = DummyDamage(Target);
			Tap(Attack);
			return 0.3f / K->LightRate;
		} });
		Steps.Add({ FString(), [this, K, PlayingMontage]()
		{
			Check(PlayingMontage() == K->Light, FString::Printf(TEXT("left mouse: %s (%s)"), K->Light, *PlayingMontage()));
			Shot(K->LightShot);
			return 1.3f;
		} });
		Steps.Add({ FString(), [this, K, Heavy, BeforeSwing]()
		{
			Check(DummyDamage(Target) > *BeforeSwing, FString::Printf(TEXT("the light attack hits the dummy (%.0f)"), DummyDamage(Target) - *BeforeSwing));
			Target->SetActorLocation(Fighter->GetActorLocation() + Fighter->GetActorForwardVector() * K->Distance + FVector(0.0, 0.0, -10.0));
			Target->GetVaesenAbilitySystem()->ResetVitals();
			Fighter->GetVaesenAbilitySystem()->ResetVitals();
			*BeforeSwing = DummyDamage(Target);
			Press(Heavy);
			return 0.35f / K->HeavyRate;
		} });
		Steps.Add({ FString(), [this, K, Heavy, PlayingMontage]()
		{
			Check(PlayingMontage() == K->Heavy, FString::Printf(TEXT("Shift + left mouse: %s (%s)"), K->Heavy, *PlayingMontage()));
			Shot(K->HeavyShot);
			Release(Heavy);
			return 1.5f;
		} });
		Steps.Add({ FString(), [this, K, Equipment, Inventory, BeforeSwing]()
		{
			Check(DummyDamage(Target) > *BeforeSwing, FString::Printf(TEXT("the heavy attack hits the dummy (%.0f)"), DummyDamage(Target) - *BeforeSwing));
			Equipment->RequestSheathe();
			return 1.6f;
		} });
		Steps.Add({ FString(), [this, K, Equipment, Inventory]()
		{
			// Put away, and out of the bag (G would throw it first).
			Equipment->UnequipToInventory(K->Slot, Inventory);
			if (UClass* Class = LoadTestClass(*Path(Weapons, K->Item)))
			{
				Inventory->RemoveItemsOfClass(Class, 1);
			}
			return 0.3f;
		} });
	}

	// --- The muzzle-loading musket: stood on its butt to load, powder, ball and ramrod ---
	// Where its butt, its muzzle and the hands are while it's loaded (the butt and muzzle above the floor under him).
	const auto MusketPose = [this](float& OutButtUp, float& OutMuzzleUp, float& OutLeftOff, float& OutRightOff)
	{
		FVector Stock, Barrel;
		if (!RiflePose(Stock, Barrel))
		{
			return false;
		}
		const UVaesenWeaponItem* Musket = Fighter->GetEquipment()->GetDrawnWeapon();
		FTransform Muzzle;
		Musket->GetWeaponActor()->GetSocketTransform(TEXT("Muzzle"), Muzzle);
		const float Floor = static_cast<float>(Fighter->GetMesh()->GetComponentLocation().Z);
		OutButtUp = static_cast<float>(Stock.Z) - Floor;
		OutMuzzleUp = static_cast<float>(Muzzle.GetLocation().Z) - Floor;
		OutLeftOff = static_cast<float>(FVector::Dist(Fighter->GetMesh()->GetSocketLocation(TEXT("hand_l")), Muzzle.GetLocation() - Barrel * 22.0));
		OutRightOff = static_cast<float>(FMath::PointDistToLine(Fighter->GetMesh()->GetSocketLocation(TEXT("hand_r")), Barrel, Muzzle.GetLocation()));
		return true;
	};
	const auto RamrodShown = [Equipment]()
	{
		const AVaesenWeaponActor* Musket = Equipment->GetDrawnWeapon() ? Equipment->GetDrawnWeapon()->GetWeaponActor() : nullptr;
		for (UActorComponent* Component : Musket ? Musket->GetComponents().Array() : TArray<UActorComponent*>())
		{
			if (Component->GetFName() == TEXT("Ramrod"))
			{
				const UStaticMeshComponent* Rod = Cast<UStaticMeshComponent>(Component);
				return Rod && !Rod->bHiddenInGame;
			}
		}
		return false;
	};
	Steps.Add({ TEXT("Musket"), [this, Inventory, Tap, Holster]()
	{
		ResetAll();
		Target->SetActorLocation(Origin + FVector(500.0, 0.0, -10.0));
		Check(GiveAndEquip(*Path(Weapons, TEXT("BP_Weapon_MuzzleLoader"))), TEXT("musket equipped"));
		if (UClass* Powder = LoadTestClass(*Path(Ammo, TEXT("BP_Ammo_PowderAndBall"))))
		{
			Inventory->TryAddItemOfClass(Powder, 3);
		}
		Tap(Holster);
		return 1.6f;
	} });
	Steps.Add({ FString(), [this, Equipment, Tap, Reload, MusketPose]()
	{
		const UVaesenRangedWeaponItem* Musket = Cast<UVaesenRangedWeaponItem>(Equipment->GetDrawnWeapon());
		Check(Musket && Musket->ReloadStyle == EVaesenReloadStyle::MuzzleLoading && Musket->GetLoadedRounds() == 0, TEXT("H drew the musket, not loaded"));
		Check(Musket && Musket->GetSound(EVaesenWeaponSound::Fire) && Musket->GetSound(EVaesenWeaponSound::Ramrod) && Musket->GetSound(EVaesenWeaponSound::HammerCock),
			TEXT("the musket has its sounds: the shot, the ramrod, the lock cocked"));
		float ButtUp = 0.0f, MuzzleUp = 0.0f, LeftOff = 0.0f, RightOff = 0.0f;
		const bool bCarried = MusketPose(ButtUp, MuzzleUp, LeftOff, RightOff);
		Check(bCarried && ButtUp > 60.0f, FString::Printf(TEXT("carried, its butt is up off the floor (%.0f cm)"), ButtUp));
		Tap(Reload);
		// To where the powder is poured.
		return Musket ? Musket->ReloadTime * 0.19f : 0.1f;
	} });
	Steps.Add({ FString(), [this, Equipment, ASC, MusketPose, RamrodShown]()
	{
		const UVaesenRangedWeaponItem* Musket = Cast<UVaesenRangedWeaponItem>(Equipment->GetDrawnWeapon());
		float ButtUp = 0.0f, MuzzleUp = 0.0f, LeftOff = 0.0f, RightOff = 0.0f;
		const bool bPose = MusketPose(ButtUp, MuzzleUp, LeftOff, RightOff);
		Check(ASC->HasMatchingGameplayTag(VaesenTags::State_Reloading) && bPose && ButtUp < 12.0f && MuzzleUp > 115.0f && MuzzleUp < 165.0f,
			FString::Printf(TEXT("loading: the musket stands on its butt (%.0f cm off the floor), its muzzle in front of the chest (%.0f cm up)"), ButtUp, MuzzleUp));
		Check(bPose && LeftOff < 16.0f && RightOff < 16.0f && !RamrodShown(),
			FString::Printf(TEXT("the left hand holds the barrel (%.0f cm off), the right pours the powder at the muzzle (%.0f cm from the bore)"), LeftOff, RightOff));
		Shot(TEXT("20a_MusketPowder"), nullptr, 0.0f, true);
		// To the top of a ramrod stroke.
		return Musket ? Musket->ReloadTime * 0.42f : 0.1f;
	} });
	Steps.Add({ FString(), [this, MusketPose, RamrodShown]()
	{
		float ButtUp = 0.0f, MuzzleUp = 0.0f, LeftOff = 0.0f, RightOff = 0.0f;
		const bool bPose = MusketPose(ButtUp, MuzzleUp, LeftOff, RightOff);
		const float HandUp = static_cast<float>(Fighter->GetMesh()->GetSocketLocation(TEXT("hand_r")).Z - Fighter->GetMesh()->GetComponentLocation().Z);
		Check(bPose && RamrodShown() && RightOff < 16.0f && HandUp > MuzzleUp,
			FString::Printf(TEXT("ramming: the ramrod in the right hand above the muzzle (the hand %.0f cm up, the muzzle %.0f; %.0f cm from the bore)"), HandUp, MuzzleUp, RightOff));
		Shot(TEXT("20b_MusketRamrod"), nullptr, 0.0f, true);
		return 0.1f;
	} });
	Steps.Add({ FString(), [this, Equipment]()
	{
		const UVaesenRangedWeaponItem* Musket = Cast<UVaesenRangedWeaponItem>(Equipment->GetDrawnWeapon());
		Shot(TEXT("20c_MusketRamrodSide"));
		return Musket ? Musket->ReloadTime * 0.39f + 0.9f : 0.1f;
	} });
	const TSharedRef<float> BeforeBall = MakeShared<float>(0.0f);
	Steps.Add({ FString(), [this, Equipment, AimOrBlock, MusketPose, RamrodShown, FaceTarget]()
	{
		const UVaesenRangedWeaponItem* Musket = Cast<UVaesenRangedWeaponItem>(Equipment->GetDrawnWeapon());
		float ButtUp = 0.0f, MuzzleUp = 0.0f, LeftOff = 0.0f, RightOff = 0.0f;
		const bool bPose = MusketPose(ButtUp, MuzzleUp, LeftOff, RightOff);
		Check(Musket && Musket->GetLoadedRounds() == 1 && bPose && ButtUp > 60.0f && !RamrodShown(),
			FString::Printf(TEXT("loaded after %.0f s, and back in both hands (its butt %.0f cm up), the ramrod put away"), Musket ? Musket->ReloadTime : 0.0f, ButtUp));
		FaceTarget();
		Press(AimOrBlock);
		return 0.8f;
	} });
	Steps.Add({ FString(), [this]() { Shot(TEXT("20d_MusketAimed")); return 0.1f; } });
	Steps.Add({ FString(), [this, Attack, BeforeBall, FaceTarget]()
	{
		Target->GetVaesenAbilitySystem()->ResetVitals();
		*BeforeBall = DummyDamage(Target);
		FaceTarget();
		Press(Attack);
		return 0.5f;
	} });
	Steps.Add({ FString(), [this, Equipment, Attack, AimOrBlock, BeforeBall]()
	{
		Check(DummyDamage(Target) > *BeforeBall, FString::Printf(TEXT("the ball hits the dummy (%.0f)"), DummyDamage(Target) - *BeforeBall));
		Release(Attack);
		Release(AimOrBlock);
		Equipment->RequestSheathe();
		return 1.2f;
	} });

	// --- The buckler: on the left arm beside a sword; right mouse raises it, left mouse from behind it bashes ---
	const TSharedRef<float> BeforeShield = MakeShared<float>(0.0f);
	const TSharedRef<float> ShieldWear = MakeShared<float>(0.0f);
	Steps.Add({ TEXT("Buckler"), [this, Inventory, Tap, Holster]()
	{
		ResetAll();
		Controller->SetControlRotation((Attacker->GetActorLocation() - Fighter->GetActorLocation()).Rotation());
		Check(GiveAndEquip(*Path(Weapons, TEXT("BP_Weapon_OldSword"))), TEXT("the sword in the main hand (replaces the musket)"));
		// Room in the bag for the buckler: the long guns and bows the steps before left there go.
		for (const TCHAR* Carried : { TEXT("BP_Weapon_MuzzleLoader"), TEXT("BP_Weapon_Crossbow"), TEXT("BP_Weapon_HuntingBow"), TEXT("BP_Weapon_KragRifle") })
		{
			if (UClass* Class = LoadTestClass(*Path(Weapons, Carried)))
			{
				Inventory->RemoveItemsOfClass(Class, 1);
			}
		}
		Check(GiveAndEquip(*Path(Weapons, TEXT("BP_Weapon_Buckler"))), TEXT("the buckler in the off hand"));
		Tap(Holster);
		return 2.0f;
	} });
	Steps.Add({ FString(), [this, Equipment, ASC, AimOrBlock]()
	{
		const UVaesenWeaponItem* Sword = Equipment->GetDrawnWeapon();
		const UVaesenMeleeWeaponItem* Buckler = Equipment->GetDrawnShield();
		Check(Sword && Sword->Category == EVaesenWeaponCategory::OneHandedSword && Buckler && Buckler->GetWeaponActor() && Buckler->GetWeaponActor()->IsInHand(),
			TEXT("H drew both: the sword in the right hand, the buckler on the left arm"));
		Check(Buckler && Buckler->CanParry() && Buckler->GetSound(EVaesenWeaponSound::Block) && Buckler->GetSound(EVaesenWeaponSound::SwingLight),
			TEXT("the buckler can guard, and has its sounds: a blow landing on it, the bash"));
		Press(AimOrBlock);
		Check(ASC->HasMatchingGameplayTag(VaesenTags::State_Blocking), TEXT("right mouse raises the guard"));
		return 0.7f;
	} });
	Steps.Add({ FString(), [this, Equipment, ASC, BeforeShield, ShieldWear]()
	{
		const UVaesenMeleeWeaponItem* Buckler = Equipment->GetDrawnShield();
		const UVaesenWeaponItem* Sword = Equipment->GetDrawnWeapon();
		const AVaesenWeaponActor* Actor = Buckler ? Buckler->GetWeaponActor() : nullptr;
		const UVaesenAnimInstance* Anim = Cast<UVaesenAnimInstance>(Fighter->GetMesh()->GetAnimInstance());
		// In front of him, its face (its X) ahead, at chest height.
		const FVector Offset = Actor ? Actor->GetActorLocation() - Fighter->GetActorLocation() : FVector::ZeroVector;
		const float Ahead = static_cast<float>(FVector::DotProduct(Offset, Fighter->GetActorForwardVector()));
		const float Facing = Actor ? static_cast<float>(FVector::DotProduct(Actor->GetActorForwardVector(), Fighter->GetActorForwardVector())) : 0.0f;
		const float Up = Actor ? static_cast<float>(Actor->GetActorLocation().Z - Fighter->GetMesh()->GetSocketLocation(TEXT("pelvis")).Z) : 0.0f;
		Check(Anim && Anim->GetShieldGuardBlend() > 0.9f && Anim->GetGuardBlend() < 0.1f && Ahead > 28.0f && Facing > 0.85f && Up > 25.0f,
			FString::Printf(TEXT("the buckler raised in front of him (%.0f cm ahead, %.0f above the pelvis, its face %.2f ahead); the sword isn't raised with it"), Ahead, Up, Facing));
		Shot(TEXT("21a_BucklerGuard"), nullptr, 0.0f, true);
		// A blow on it (past the parry window: a block): the buckler takes it and its wear, not the sword.
		const float Health = ASC->GetNumericAttribute(UVaesenAttributeSet::GetHealthAttribute());
		const float SwordBefore = Sword ? Sword->GetDurability() : 0.0f;
		*ShieldWear = Buckler ? Buckler->GetDurability() : 0.0f;
		FVaesenDamagePacket Swing;
		Swing.Entries.Emplace(VaesenTags::Damage_Slashing, 10.0f);
		UVaesenCombatLibrary::ApplyDamagePacket(Attacker, Fighter, Swing, FHitResult(), nullptr);
		const float Taken = Health - ASC->GetNumericAttribute(UVaesenAttributeSet::GetHealthAttribute());
		Check(Taken > 0.0f && Taken < 4.0f, FString::Printf(TEXT("a blow of 10 on the buckler: %.1f gets through"), Taken));
		Check(Buckler && Buckler->GetDurability() < *ShieldWear && Sword && FMath::IsNearlyEqual(Sword->GetDurability(), SwordBefore),
			FString::Printf(TEXT("the buckler wears (%.2f), the sword doesn't"), Buckler ? *ShieldWear - Buckler->GetDurability() : 0.0f));
		Check(Anim && Anim->WasGuardKnocked(0.1f), TEXT("and it's knocked back"));
		return 0.12f;
	} });
	Steps.Add({ FString(), [this, Tap, Attack, BeforeShield]()
	{
		Shot(TEXT("21b_BucklerKnocked"), nullptr, 0.0f, true);
		// From behind it, left mouse bashes with it.
		Target->SetActorLocation(Fighter->GetActorLocation() + Fighter->GetActorForwardVector() * 100.0f + FVector(0.0, 0.0, -10.0));
		Target->GetVaesenAbilitySystem()->ResetVitals();
		Fighter->GetVaesenAbilitySystem()->ResetVitals();
		*BeforeShield = DummyDamage(Target);
		Tap(Attack);
		return 0.25f;
	} });
	Steps.Add({ FString(), [this, ASC, AimOrBlock, PlayingMontage]()
	{
		Check(PlayingMontage() == TEXT("AM_1HM_Stab01_Mirrored_Bash") && !ASC->HasMatchingGameplayTag(VaesenTags::State_Blocking),
			FString::Printf(TEXT("left mouse from behind the buckler: a bash with it, the guard dropped (%s)"), *PlayingMontage()));
		Shot(TEXT("21c_BucklerBash"));
		Release(AimOrBlock);
		return 1.2f;
	} });
	Steps.Add({ FString(), [this, Tap, Attack, BeforeShield]()
	{
		Check(DummyDamage(Target) > *BeforeShield, FString::Printf(TEXT("the bash hits the dummy (%.0f)"), DummyDamage(Target) - *BeforeShield));
		// Without the guard up, left mouse is the sword's.
		Tap(Attack);
		return 0.3f;
	} });
	Steps.Add({ FString(), [this, PlayingMontage]()
	{
		Check(PlayingMontage() == TEXT("AM_1HM_Slash01"), FString::Printf(TEXT("the guard down, left mouse swings the sword (%s)"), *PlayingMontage()));
		return 1.3f;
	} });
	Steps.Add({ FString(), [this, Equipment]()
	{
		Equipment->RequestSheathe();
		return 1.6f;
	} });
	Steps.Add({ FString(), [this, Equipment, Inventory]()
	{
		Equipment->UnequipToInventory(EVaesenEquipmentSlot::OffHand, Inventory);
		if (UClass* Class = LoadTestClass(*Path(Weapons, TEXT("BP_Weapon_Buckler"))))
		{
			Inventory->RemoveItemsOfClass(Class, 1);
		}
		return 0.3f;
	} });
}
