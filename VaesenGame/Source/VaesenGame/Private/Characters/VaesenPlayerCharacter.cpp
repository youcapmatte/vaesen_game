#include "Characters/VaesenPlayerCharacter.h"
#include "AbilitySystemComponent.h"
#include "Abilities/VaesenAttributeSet.h"
#include "Abilities/GameplayAbilityTypes.h"
#include "Abilities/VaesenCheck.h"
#include "Abilities/VaesenConditions.h"
#include "Abilities/VaesenGameplayTags.h"
#include "Abilities/VaesenInjuryComponent.h"
#include "Abilities/VaesenRulesSettings.h"
#include "Serialization/JsonSerializer.h"
#include "Serialization/JsonWriter.h"
#include "Abilities/VaesenCombatComponent.h"
#include "Abilities/VaesenRulesDebug.h"
#include "Abilities/VaesenSkillComponent.h"
#include "Dom/JsonObject.h"

#include "Appearance/VaesenAppearanceComponent.h"
#include "Appearance/VaesenAppearancePresets.h"
#include "Appearance/VaesenRetargetAnimInstance.h"
#include "Appearance/VaesenSkinToneTable.h"
#include "Camera/CameraComponent.h"
#include "Characters/VaesenCharacterMovementComponent.h"
#include "Components/CapsuleComponent.h"
#include "Components/LODSyncComponent.h"
#include "Animation/AnimSequence.h"
#include "GameFramework/GameStateBase.h"
#include "Riding/VaesenHorse.h"
#include "Riding/VaesenRidingAnimInstance.h"
#include "Core/VaesenSettings.h"
#include "Engine/DataTable.h"
#include "GroomComponent.h"
#include "Player/VaesenPlayerState.h"
#include "Retargeter/IKRetargeter.h"
#include "EnhancedInputComponent.h"
#include "Components/CapsuleComponent.h"
#include "GameFramework/CharacterMovementComponent.h"
#include "Camera/PlayerCameraManager.h"
#include "Components/SkeletalMeshComponent.h"
#include "GameFramework/Controller.h"
#include "GameFramework/PlayerController.h"
#include "GameFramework/SpringArmComponent.h"
#include "InputActionValue.h"
#include "Interaction/VaesenInteractorComponent.h"
#include "Inventory/VaesenEquipmentComponent.h"
#include "Inventory/VaesenInventoryComponent.h"
#include "Inventory/VaesenInventorySave.h"
#include "Online/VaesenServerApiSubsystem.h"
#include "Engine/GameInstance.h"
#include "TimerManager.h"
#include "Inventory/VaesenQuickSlotComponent.h"
#include "Player/VaesenPlayerController.h"
#include "Materials/MaterialInterface.h"
#include "Misc/ConfigCacheIni.h"
#include "Net/UnrealNetwork.h"
#include "World/VaesenCarriage.h"

namespace VaesenPlayerCharacter
{
	TAutoConsoleVariable<bool> CVarTendBystanders(
		TEXT("Vaesen.Residents.Spare"), true,
		TEXT("Where they are drawn, the town's people do with less detail and animation far off and out of sight. False, for those who come from then on: as costly as players, to compare."), ECVF_Cheat);

	TAutoConsoleVariable<int32> CVarTestAppearance(
		TEXT("vaesen.TestAppearance"), 0,
		TEXT("Player characters without a character ID (editor play) get a generated MetaHuman look from this seed. 0: off (the mannequin)."),
		ECVF_Cheat);
}

AVaesenPlayerCharacter::AVaesenPlayerCharacter()
{
	// Its own player gets its gameplay effects in full; everyone else its tags and cues.
	AbilitySystem->SetReplicationMode(EGameplayEffectReplicationMode::Mixed);
	Skills = CreateDefaultSubobject<UVaesenSkillComponent>(TEXT("Skills"));
	Combat = CreateDefaultSubobject<UVaesenCombatComponent>(TEXT("Combat"));
	Appearance = CreateDefaultSubobject<UVaesenAppearanceComponent>(TEXT("Appearance"));
	// The camera follows the controller's rotation; the character itself turns toward its movement (see base class).
	CameraBoom = CreateDefaultSubobject<USpringArmComponent>(TEXT("CameraBoom"));
	CameraBoom->SetupAttachment(RootComponent);
	CameraBoom->TargetArmLength = 400.f;
	CameraBoom->bUsePawnControlRotation = true;
	// Look over the shoulder from slightly above the head; the boom pulls in when something blocks the view.
	CameraBoom->SocketOffset = FVector(0.f, 0.f, 60.f);
	CameraBoom->bDoCollisionTest = true;

	FollowCamera = CreateDefaultSubobject<UCameraComponent>(TEXT("FollowCamera"));
	FollowCamera->SetupAttachment(CameraBoom, USpringArmComponent::SocketName);
	FollowCamera->bUsePawnControlRotation = false;

	Interactor = CreateDefaultSubobject<UVaesenInteractorComponent>(TEXT("Interactor"));

	// The player's own things: only they can open it.
	Inventory = CreateDefaultSubobject<UVaesenInventoryComponent>(TEXT("Inventory"));
	Inventory->DisplayName = NSLOCTEXT("VaesenInventory", "PlayerInventory", "Inventory");
	Inventory->Capacity = 24;
	Inventory->bAccessibleByOthers = false;

	QuickSlots = CreateDefaultSubobject<UVaesenQuickSlotComponent>(TEXT("QuickSlots"));

	// Players dress piece by piece; full-body armor is for NPCs.
	Equipment->bAllowFullBodyArmor = false;

	// Movement feel (UE Third Person template values; tune in BP_VaesenPlayerCharacter).
	UCharacterMovementComponent* Movement = GetCharacterMovement();
	Movement->MaxWalkSpeed = 500.f;
	Movement->MinAnalogWalkSpeed = 20.f;
	Movement->BrakingDecelerationWalking = 2000.f;
	Movement->BrakingDecelerationFalling = 1500.f;
	Movement->JumpZVelocity = 700.f;
	Movement->AirControl = 0.35f;
}

void AVaesenPlayerCharacter::GetLifetimeReplicatedProps(TArray<FLifetimeProperty>& OutLifetimeProps) const
{
	Super::GetLifetimeReplicatedProps(OutLifetimeProps);

	// The owner switches view mode itself; everyone else learns it from the server.
	DOREPLIFETIME_CONDITION(AVaesenPlayerCharacter, bFirstPerson, COND_SkipOwner);
	DOREPLIFETIME(AVaesenPlayerCharacter, MountState);
	DOREPLIFETIME(AVaesenPlayerCharacter, Carriage);
	DOREPLIFETIME(AVaesenPlayerCharacter, CarriageSeat);
}

void AVaesenPlayerCharacter::BeginPlay()
{
	// Before the components' BeginPlay: the appearance component applies a look it already has (set on possession) then.
	const UVaesenSettings* const Settings = UVaesenSettings::Get();
	Appearance->PresetTable = Settings->AppearancePresets.LoadSynchronous();
	Appearance->SkinToneTable = Settings->SkinToneTable.LoadSynchronous();
	// The MetaHuman sits on the mannequin mesh, which keeps the character's animation and gameplay.
	Appearance->AttachParent = GetMesh();
	Appearance->OnMetaHumanReady.AddUObject(this, &AVaesenPlayerCharacter::HandleMetaHumanReady);
	Super::BeginPlay();
	DesiredCameraDistance = FMath::Clamp(CameraBoom->TargetArmLength, MinThirdPersonDistance, MaxCameraDistance);
	CameraBoom->TargetArmLength = DesiredCameraDistance;
	CameraBoomHeight = CameraBoom->GetRelativeLocation().Z;

	// Only matters while this camera is the view, i.e. for this character's own player.
	if (InteractionOutlineMaterial)
	{
		FollowCamera->PostProcessSettings.AddBlendable(InteractionOutlineMaterial, 1.0f);
	}
}

void AVaesenPlayerCharacter::SetupPlayerInputComponent(UInputComponent* PlayerInputComponent)
{
	Super::SetupPlayerInputComponent(PlayerInputComponent);

	UEnhancedInputComponent* EnhancedInput = Cast<UEnhancedInputComponent>(PlayerInputComponent);
	if (!EnhancedInput)
	{
		return;
	}

	if (MoveAction)
	{
		EnhancedInput->BindAction(MoveAction, ETriggerEvent::Triggered, this, &AVaesenPlayerCharacter::Move);
	}
	if (LookAction)
	{
		EnhancedInput->BindAction(LookAction, ETriggerEvent::Triggered, this, &AVaesenPlayerCharacter::Look);
	}
	if (JumpAction)
	{
		EnhancedInput->BindAction(JumpAction, ETriggerEvent::Started, this, &AVaesenPlayerCharacter::JumpPressed);
		EnhancedInput->BindAction(JumpAction, ETriggerEvent::Completed, this, &ACharacter::StopJumping);
	}
	if (ZoomAction)
	{
		EnhancedInput->BindAction(ZoomAction, ETriggerEvent::Triggered, this, &AVaesenPlayerCharacter::Zoom);
	}
	if (InteractAction)
	{
		EnhancedInput->BindAction(InteractAction, ETriggerEvent::Started, this, &AVaesenPlayerCharacter::BeginInteract);
		EnhancedInput->BindAction(InteractAction, ETriggerEvent::Completed, this, &AVaesenPlayerCharacter::EndInteract);
	}
	if (InventoryAction)
	{
		EnhancedInput->BindAction(InventoryAction, ETriggerEvent::Started, this, &AVaesenPlayerCharacter::ToggleInventory);
	}
	for (int32 Index = 0; Index < QuickSlotActions.Num(); ++Index)
	{
		if (QuickSlotActions[Index])
		{
			EnhancedInput->BindAction(QuickSlotActions[Index], ETriggerEvent::Started, this, &AVaesenPlayerCharacter::UseQuickSlot, Index);
		}
	}

	// Riding: the gait keys work without input assets (plain keys), until actions are assigned.
	if (GallopAction)
	{
		EnhancedInput->BindAction(GallopAction, ETriggerEvent::Started, this, &AVaesenPlayerCharacter::BeginGallop);
		EnhancedInput->BindAction(GallopAction, ETriggerEvent::Completed, this, &AVaesenPlayerCharacter::EndGallop);
	}
	else
	{
		PlayerInputComponent->BindKey(EKeys::LeftShift, IE_Pressed, this, &AVaesenPlayerCharacter::BeginGallop);
		PlayerInputComponent->BindKey(EKeys::LeftShift, IE_Released, this, &AVaesenPlayerCharacter::EndGallop);
	}
	if (AttackAction)
	{
		EnhancedInput->BindAction(AttackAction, ETriggerEvent::Started, this, &AVaesenPlayerCharacter::AttackPressed);
	}
	else
	{
		PlayerInputComponent->BindKey(EKeys::LeftMouseButton, IE_Pressed, this, &AVaesenPlayerCharacter::AttackPressed);
	}
	if (ReloadAction)
	{
		EnhancedInput->BindAction(ReloadAction, ETriggerEvent::Started, this, &AVaesenPlayerCharacter::ReloadPressed);
	}
	else
	{
		PlayerInputComponent->BindKey(EKeys::R, IE_Pressed, this, &AVaesenPlayerCharacter::ReloadPressed);
	}
	PlayerInputComponent->BindKey(EKeys::T, IE_Pressed, this, &AVaesenPlayerCharacter::TreatPressed);
	PlayerInputComponent->BindKey(EKeys::V, IE_Pressed, this, &AVaesenPlayerCharacter::FocusPressed);
	PlayerInputComponent->BindKey(EKeys::V, IE_Released, this, &AVaesenPlayerCharacter::FocusReleased);
	if (WalkAction)
	{
		EnhancedInput->BindAction(WalkAction, ETriggerEvent::Started, this, &AVaesenPlayerCharacter::ToggleWalk);
	}
	else
	{
		PlayerInputComponent->BindKey(EKeys::LeftControl, IE_Pressed, this, &AVaesenPlayerCharacter::ToggleWalk);
	}
}

void AVaesenPlayerCharacter::Move(const FInputActionValue& Value)
{
	// The horse stands while its rider climbs on or off.
	const UVaesenCharacterMovementComponent* const Riding = Cast<UVaesenCharacterMovementComponent>(GetCharacterMovement());
	if (!Controller || (Riding && Riding->IsRideLocked()))
	{
		return;
	}

	const FVector2D Input = Value.Get<FVector2D>();
	if (IsSeated())
	{
		// A passenger sits still.
		return;
	}

	const FRotator YawRotation(0.f, Controller->GetControlRotation().Yaw, 0.f);
	AddMovementInput(FRotationMatrix(YawRotation).GetUnitAxis(EAxis::X), Input.Y);
	AddMovementInput(FRotationMatrix(YawRotation).GetUnitAxis(EAxis::Y), Input.X);
}

void AVaesenPlayerCharacter::JumpPressed()
{
	if (IsSeated())
	{
		ServerLeaveSeat();
	}
	else
	{
		Jump();
	}
}

void AVaesenPlayerCharacter::SetSeat(AVaesenCarriage* InCarriage, int32 Seat)
{
	if (HasAuthority())
	{
		if (InCarriage && MountState.Horse)
		{
			// Off the horse first: a character is in one seat at a time.
			Dismount(true);
		}
		Carriage = InCarriage;
		CarriageSeat = static_cast<uint8>(FMath::Clamp(Seat, 0, 255));
		ApplySeat();
		ForceNetUpdate();
	}
}

void AVaesenPlayerCharacter::OnRep_Seat()
{
	ApplySeat();
}

void AVaesenPlayerCharacter::ApplySeat()
{
	UCharacterMovementComponent* const Movement = GetCharacterMovement();
	USceneComponent* const Seat = Carriage ? Carriage->GetSeat(CarriageSeat) : nullptr;
	if (Seat)
	{
		// Fastened to the seat: the carriage carries the character, which neither moves nor is in anyone's way.
		SeatedIn = Carriage;
		Movement->StopMovementImmediately();
		Movement->DisableMovement();
		// The seat decides where the character is, on the server as here: what the two think is not compared.
		Movement->bIgnoreClientMovementErrorChecksAndCorrection = true;
		GetCapsuleComponent()->SetCollisionEnabled(ECollisionEnabled::NoCollision);
		AttachToComponent(Seat, FAttachmentTransformRules::SnapToTargetNotIncludingScale);
	}
	else if (SeatedIn.IsValid() || GetAttachParentActor())
	{
		SeatedIn.Reset();
		DetachFromActor(FDetachmentTransformRules::KeepWorldTransform);
		// Upright again, whatever slope the carriage stood on.
		SetActorRotation(FRotator(0.0, GetActorRotation().Yaw, 0.0));
		GetCapsuleComponent()->SetCollisionEnabled(ECollisionEnabled::QueryAndPhysics);
		Movement->bIgnoreClientMovementErrorChecksAndCorrection = false;
		Movement->SetMovementMode(MOVE_Falling);
	}
}

void AVaesenPlayerCharacter::ServerLeaveSeat_Implementation()
{
	if (Carriage)
	{
		Carriage->Leave(this);
	}
}

void AVaesenPlayerCharacter::Look(const FInputActionValue& Value)
{
	const FVector2D Input = Value.Get<FVector2D>();
	AddControllerYawInput(Input.X);
	AddControllerPitchInput(Input.Y);
}

void AVaesenPlayerCharacter::BeginInteract()
{
	// From the saddle, with nothing in reach to interact with, the key gets off.
	if (MountState.Horse && !Interactor->GetViewedInteractionComponent())
	{
		ServerDismount();
		return;
	}
	Interactor->BeginInteract();
}

void AVaesenPlayerCharacter::EndInteract()
{
	Interactor->EndInteract();
}

void AVaesenPlayerCharacter::ToggleInventory()
{
	if (AVaesenPlayerController* PlayerController = Cast<AVaesenPlayerController>(GetController()))
	{
		PlayerController->ToggleInventory();
	}
}

void AVaesenPlayerCharacter::UseQuickSlot(int32 Index)
{
	QuickSlots->RequestUse(Index);
}

void AVaesenPlayerCharacter::Zoom(const FInputActionValue& Value)
{
	const float Steps = Value.Get<float>();
	if (FMath::IsNearlyZero(Steps))
	{
		return;
	}

	if (Steps > 0.0f)
	{
		// Zooming in: down to the closest third-person distance, then on into the head.
		DesiredCameraDistance = DesiredCameraDistance <= MinThirdPersonDistance + KINDA_SMALL_NUMBER
			? 0.0f
			: FMath::Max(MinThirdPersonDistance, DesiredCameraDistance - ZoomStep * Steps);
		return;
	}

	// Zooming out: first person comes back out to the closest third-person distance.
	if (bFirstPerson || DesiredCameraDistance <= 0.0f)
	{
		SetFirstPerson(false);
		DesiredCameraDistance = MinThirdPersonDistance;
		return;
	}
	DesiredCameraDistance = FMath::Min(MaxCameraDistance, DesiredCameraDistance - ZoomStep * Steps);
}

void AVaesenPlayerCharacter::Tick(float DeltaSeconds)
{
	Super::Tick(DeltaSeconds);

	// Just off a horse: the two pass through each other until they have stepped apart (the climb down ends close by).
	if (AVaesenHorse* const Parting = PartingHorse.Get())
	{
		const float Apart = GetCapsuleComponent()->GetScaledCapsuleRadius() + Parting->GetCapsuleComponent()->GetScaledCapsuleRadius() + 5.0f;
		if (MountState.Horse || FVector::DistSquared2D(GetActorLocation(), Parting->GetActorLocation()) > FMath::Square(Apart))
		{
			GetCapsuleComponent()->IgnoreActorWhenMoving(Parting, false);
			Parting->GetCapsuleComponent()->IgnoreActorWhenMoving(this, false);
			PartingHorse.Reset();
		}
	}

	if (IsNpc())
	{
		// On the server it is controlled "locally", but nobody looks through its camera.
		CameraBoom->SetComponentTickEnabled(false);
		if (IsBystander() && GetNetMode() != NM_DedicatedServer && VaesenPlayerCharacter::CVarTendBystanders.GetValueOnGameThread())
		{
			TendBystander();
		}
		return;
	}
	if (!IsLocallyControlled())
	{
		return;
	}

	VaesenRulesDebug::DrawOverlay(*this);

	CameraBoom->TargetArmLength = FMath::FInterpTo(CameraBoom->TargetArmLength, DesiredCameraDistance, DeltaSeconds, ZoomInterpSpeed);

	// The saddle lifts the camera with the rider.
	const AVaesenHorse* const Ridden = bMountApplied ? AppliedMount.Get() : nullptr;
	const float WantedRaise = Ridden ? Ridden->RiderRaise : 0.0f;
	if (!FMath::IsNearlyEqual(CameraRaise, WantedRaise, 0.01f))
	{
		CameraRaise = FMath::FInterpTo(CameraRaise, WantedRaise, DeltaSeconds, 6.0f);
		FVector BoomLocation = CameraBoom->GetRelativeLocation();
		BoomLocation.Z = CameraBoomHeight + CameraRaise;
		CameraBoom->SetRelativeLocation(BoomLocation);
	}

	// Gliding into the head: switch to first person once the camera is nearly there.
	if (!bFirstPerson && DesiredCameraDistance <= 0.0f && CameraBoom->TargetArmLength <= FirstPersonSwitchDistance)
	{
		CameraBoom->TargetArmLength = 0.0f;
		SetFirstPerson(true);
	}

	if (bFirstPerson)
	{
		FollowCamera->SetWorldLocation(GetFirstPersonEyeLocation(DeltaSeconds));
	}
}

FVector AVaesenPlayerCharacter::GetFirstPersonEyeLocation(float DeltaSeconds)
{
	const UCharacterMovementComponent* Movement = GetCharacterMovement();
	const bool bOnGround = Movement->IsMovingOnGround();
	const float Speed = GetVelocity().Size2D();

	// Bob grows with speed (walking = 1, running more), and fades out in the air.
	const float WalkSpeed = FMath::Max(Movement->MaxWalkSpeed, 1.0f);
	const float TargetWeight = bOnGround ? FMath::Clamp(Speed / WalkSpeed, 0.0f, 1.5f) : 0.0f;
	BobWeight = FMath::FInterpTo(BobWeight, TargetWeight, DeltaSeconds, 6.0f);
	if (bOnGround)
	{
		BobPhase = FMath::Fmod(BobPhase + DeltaSeconds * UE_TWO_PI * Speed / StrideLength, UE_TWO_PI);
	}

	// Two dips per stride (one per step) and one sway left-right per stride.
	const float Bob = FMath::Sin(2.0f * BobPhase) * BobHeight * BobWeight;
	const float Sway = FMath::Sin(BobPhase) * BobSway * BobWeight;

	// Slow breathing, only while standing still.
	const float Time = GetWorld()->GetTimeSeconds();
	const float Breathing = FMath::Sin(Time * UE_TWO_PI * BreathingRate) * BreathingHeight * (1.0f - FMath::Min(BobWeight, 1.0f));

	// Landing: remember how fast we fell, dip in Landed(), ease back up.
	if (Movement->IsFalling())
	{
		LastFallSpeed = FMath::Max(0.0f, -GetVelocity().Z);
	}
	LandingOffset = FMath::FInterpTo(LandingOffset, 0.0f, DeltaSeconds, 5.0f);

	const FVector TargetOffset = (GetActorRightVector() * Sway + FVector::UpVector * (Bob + Breathing + LandingOffset)) * GetCameraMotionScale();
	MotionOffset = FMath::VInterpTo(MotionOffset, TargetOffset, DeltaSeconds, MotionSmoothing);

	return GetActorLocation()
		+ FVector::UpVector * (FirstPersonEyeHeight + CameraRaise)
		+ GetActorForwardVector() * FirstPersonForwardOffset
		+ MotionOffset;
}

void AVaesenPlayerCharacter::Landed(const FHitResult& Hit)
{
	Super::Landed(Hit);

	// Small hops don't dip; a long fall dips up to LandingDip.
	constexpr float NoDipBelowSpeed = 300.0f;
	constexpr float FullDipAtSpeed = 1200.0f;
	const float Alpha = FMath::Clamp((LastFallSpeed - NoDipBelowSpeed) / (FullDipAtSpeed - NoDipBelowSpeed), 0.0f, 1.0f);
	LandingOffset = -LandingDip * Alpha;
	LastFallSpeed = 0.0f;
}

namespace VaesenCameraSettings
{
	const TCHAR* Section = TEXT("Vaesen.Camera");
	const TCHAR* MotionScaleKey = TEXT("MotionScale");
}

void AVaesenPlayerCharacter::SetCameraMotionScale(float Scale)
{
	GConfig->SetFloat(VaesenCameraSettings::Section, VaesenCameraSettings::MotionScaleKey, FMath::Clamp(Scale, 0.0f, 1.0f), GGameUserSettingsIni);
	GConfig->Flush(false, GGameUserSettingsIni);
}

float AVaesenPlayerCharacter::GetCameraMotionScale()
{
	float Scale = 1.0f;
	GConfig->GetFloat(VaesenCameraSettings::Section, VaesenCameraSettings::MotionScaleKey, Scale, GGameUserSettingsIni);
	return FMath::Clamp(Scale, 0.0f, 1.0f);
}

void AVaesenPlayerCharacter::SetFirstPerson(bool bInFirstPerson)
{
	if (bFirstPerson == bInFirstPerson)
	{
		return;
	}

	bFirstPerson = bInFirstPerson;
	ApplyViewMode();
	if (!HasAuthority())
	{
		ServerSetFirstPerson(bInFirstPerson);
	}
}

void AVaesenPlayerCharacter::ServerSetFirstPerson_Implementation(bool bInFirstPerson)
{
	bFirstPerson = bInFirstPerson;
	ApplyViewMode();
}

void AVaesenPlayerCharacter::OnRep_FirstPerson()
{
	ApplyViewMode();
}

void AVaesenPlayerCharacter::PossessedBy(AController* NewController)
{
	Super::PossessedBy(NewController);
	ApplyCharacterAppearance();
	ApplySavedInventory();
	ApplyCharacterStats();
	if (!Injuries->OnNotStabilised.IsBoundToObject(this))
	{
		Injuries->OnNotStabilised.AddUObject(this, &AVaesenPlayerCharacter::TakenOutOfMystery);
	}
}

void AVaesenPlayerCharacter::AttackPressed()
{
	// Not from the saddle, and not while the mouse is for the inventory.
	const AVaesenPlayerController* const Player = Cast<AVaesenPlayerController>(GetController());
	if (!MountState.Horse && !(Player && Player->IsInventoryOpen()))
	{
		Combat->Attack();
	}
}

void AVaesenPlayerCharacter::ReloadPressed()
{
	Combat->Reload();
}

void AVaesenPlayerCharacter::ServerRulesDebug_Implementation(const FString& Command)
{
	VaesenRulesDebug::Run(*this, Command);
}

void AVaesenPlayerCharacter::ApplyCharacterStats()
{
	const AVaesenPlayerState* const State = GetPlayerState<AVaesenPlayerState>();
	if (!HasAuthority() || !State || !State->GetSavedAttributes())
	{
		return;
	}

	for (const TPair<FGameplayTag, FGameplayAttribute>& One : UVaesenAttributeSet::CoreAttributes())
	{
		// "Attribute.Physique" is "physique" in the record.
		const FString Field = One.Value.GetName().ToLower();
		double Value = 0.0;
		if (State->GetSavedAttributes()->TryGetNumberField(Field, Value))
		{
			AbilitySystem->SetNumericAttributeBase(One.Value, FMath::Clamp((float)Value, UVaesenAttributeSet::MinAttribute, UVaesenAttributeSet::MaxAttribute));
		}
	}

	TMap<FGameplayTag, int32> Known;
	if (const TSharedPtr<FJsonObject>& Saved = State->GetSavedSkills())
	{
		for (const auto& One : Saved->Values)
		{
			// A skill this build does not have (another setting's, or a later one) is left in the record, unused.
			const FGameplayTag Skill = FGameplayTag::RequestGameplayTag(FName(*FString(One.Key)), false);
			double Value = 0.0;
			if (Skill.IsValid() && One.Value.IsValid() && One.Value->TryGetNumber(Value))
			{
				Known.Add(Skill, (int32)Value);
			}
		}
	}
	Skills->SetSkills(Known);
	RefillPools();
	ApplySavedInjuries();
}

void AVaesenPlayerCharacter::ApplySavedInjuries()
{
	const AVaesenPlayerState* const State = GetPlayerState<AVaesenPlayerState>();
	if (!HasAuthority() || !State || bInjuriesRestored)
	{
		return;
	}
	bInjuriesRestored = true;
	Injuries->RestoreFromJson(State->GetSavedInjuries());
	// The time between mysteries heals, and worsens what nobody treated.
	if (State->GetInjuriesSavedAt() > 0.0)
	{
		const double RealMinutes = FMath::Max(0.0, (FDateTime::UtcNow().ToUnixTimestamp() - State->GetInjuriesSavedAt()) / 60.0);
		Injuries->PassTime((float)(RealMinutes * UVaesenRulesSettings::Get()->DowntimeMinutesPerRealMinute));
	}
	Injuries->OnInjuriesChanged.AddUObject(this, &AVaesenPlayerCharacter::MarkInjuriesChanged);
}

void AVaesenPlayerCharacter::MarkInjuriesChanged()
{
	bInjuriesChanged = true;
	// The player state carries them to the next map of this server, where the record is not read again.
	if (AVaesenPlayerState* const State = GetPlayerState<AVaesenPlayerState>())
	{
		State->SetSavedInjuries(Injuries->ToJson(), FDateTime::UtcNow());
	}
	if (!GetWorldTimerManager().IsTimerActive(SaveInjuriesTimer))
	{
		GetWorldTimerManager().SetTimer(SaveInjuriesTimer, this, &AVaesenPlayerCharacter::SaveInjuriesNow, 3.0f, false);
	}
}

void AVaesenPlayerCharacter::SaveInjuriesNow()
{
	bInjuriesChanged = false;
	UVaesenServerApiSubsystem* const ServerApi = GetGameInstance() ? GetGameInstance()->GetSubsystem<UVaesenServerApiSubsystem>() : nullptr;
	// The same character as the inventory's: known only once the API answered about it.
	if (ServerApi && !SavedInventoryCharacterId.IsEmpty())
	{
		FString Json;
		FJsonSerializer::Serialize(Injuries->ToJson(), TJsonWriterFactory<>::Create(&Json));
		ServerApi->SaveInjuries(SavedInventoryCharacterId, Json);
	}
}

void AVaesenPlayerCharacter::TakenOutOfMystery()
{
	VaesenConditions::Apply(*AbilitySystem, {}, FGameplayTagContainer::CreateFromArray(TArray<FGameplayTag>{ VaesenTags::State_TakenOut, VaesenTags::State_Unconscious }));
	UE_LOG(LogVaesenRules, Log, TEXT("%s is out of the mystery"), *GetName());
}

void AVaesenPlayerCharacter::TreatPressed()
{
	const AController* const Player = GetController();
	if (!Player || !IsLocallyControlled())
	{
		return;
	}
	// Whoever is looked at, within reach; else oneself.
	FVector Origin;
	FRotator View;
	Player->GetPlayerViewPoint(Origin, View);
	FHitResult Hit;
	FCollisionQueryParams Params(SCENE_QUERY_STAT(VaesenTreat), false, this);
	FCollisionObjectQueryParams Objects(ECC_Pawn);
	const float Reach = UVaesenRulesSettings::Get()->TreatRange + FVector::Dist(Origin, GetActorLocation());
	AVaesenBaseCharacter* Patient = GetWorld()->LineTraceSingleByObjectType(Hit, Origin, Origin + View.Vector() * Reach, Objects, Params)
		? Cast<AVaesenBaseCharacter>(Hit.GetActor()) : nullptr;
	if (!Patient)
	{
		Patient = this;
	}

	// The injury that most needs it: one that bleeds first, then the worst.
	const UVaesenRulesSettings* const Rules = UVaesenRulesSettings::Get();
	const FVaesenActiveInjury* Chosen = nullptr;
	bool bChosenSurgery = false;
	for (const FVaesenActiveInjury& Injury : Patient->GetInjuries()->GetInjuries())
	{
		const FVaesenInjuryDefinition* const Definition = Rules->FindInjury(Injury.InjuryId);
		if (!Definition || Injury.bTreated || Definition->RequiredTreatment == EVaesenTreatment::None)
		{
			continue;
		}
		const bool bSurgery = Definition->RequiredTreatment == EVaesenTreatment::Surgery;
		if (bSurgery && Patient == this)
		{
			continue;
		}
		if (!Chosen || (Injury.bBleeding && !Chosen->bBleeding) || (Injury.bBleeding == Chosen->bBleeding && Injury.Severity > Chosen->Severity))
		{
			Chosen = &Injury;
			bChosenSurgery = bSurgery;
		}
	}
	if (Chosen || (Patient != this && Patient->GetInjuries()->IsDowned()))
	{
		ServerTreat(Patient, Chosen ? Chosen->Key : 0, bChosenSurgery);
	}
}

void AVaesenPlayerCharacter::ServerTreat_Implementation(AVaesenBaseCharacter* Patient, int32 InjuryKey, bool bSurgery)
{
	if (Patient)
	{
		FGameplayEventData Data;
		Data.Instigator = this;
		Data.Target = Patient;
		Data.EventMagnitude = InjuryKey;
		AbilitySystem->HandleGameplayEvent(bSurgery ? VaesenTags::Ability_Surgery : VaesenTags::Ability_FirstAid, &Data);
	}
}

void AVaesenPlayerCharacter::FocusPressed()
{
	ServerSetFocus(true);
}

void AVaesenPlayerCharacter::FocusReleased()
{
	ServerSetFocus(false);
}

void AVaesenPlayerCharacter::ServerSetFocus_Implementation(bool bFocus)
{
	if (bFocus)
	{
		FGameplayEventData Data;
		Data.Instigator = this;
		Data.Target = this;
		AbilitySystem->HandleGameplayEvent(VaesenTags::Ability_Focus, &Data);
	}
	else
	{
		const FGameplayTagContainer Focus(VaesenTags::Ability_Focus);
		AbilitySystem->CancelAbilities(&Focus);
	}
}

void AVaesenPlayerCharacter::EndPlay(const EEndPlayReason::Type EndPlayReason)
{
	if (bInventoryChanged)
	{
		SaveInventoryNow();
	}
	if (bInjuriesChanged)
	{
		SaveInjuriesNow();
	}
	// A rider who leaves the world leaves the horse standing.
	if (bMountApplied)
	{
		MountState = FVaesenMountState();
		ApplyMount();
	}
	Super::EndPlay(EndPlayReason);
}

void AVaesenPlayerCharacter::ApplySavedInventory()
{
	const AVaesenPlayerState* const State = GetPlayerState<AVaesenPlayerState>();
	if (!HasAuthority() || !State || !State->IsInventoryLoaded() || State->GetCharacterId().IsEmpty() || !SavedInventoryCharacterId.IsEmpty())
	{
		return;
	}
	SavedInventoryCharacterId = State->GetCharacterId();

	if (const TSharedPtr<FJsonObject>& Saved = State->GetSavedInventory())
	{
		VaesenInventorySave::Restore(*this, *Saved);
	}

	Inventory->OnInventoryUpdated.AddUniqueDynamic(this, &AVaesenPlayerCharacter::MarkInventoryChanged);
	GetEquipment()->OnEquipmentChanged.AddUniqueDynamic(this, &AVaesenPlayerCharacter::MarkInventoryChanged);
	QuickSlots->OnQuickSlotsChanged.AddUniqueDynamic(this, &AVaesenPlayerCharacter::MarkInventoryChanged);
}

void AVaesenPlayerCharacter::MarkInventoryChanged()
{
	bInventoryChanged = true;
	if (!GetWorldTimerManager().IsTimerActive(SaveInventoryTimer))
	{
		GetWorldTimerManager().SetTimer(SaveInventoryTimer, this, &AVaesenPlayerCharacter::SaveInventoryNow, 3.0f, false);
	}
}

void AVaesenPlayerCharacter::SaveInventoryNow()
{
	bInventoryChanged = false;
	UVaesenServerApiSubsystem* const ServerApi = GetGameInstance() ? GetGameInstance()->GetSubsystem<UVaesenServerApiSubsystem>() : nullptr;
	if (ServerApi && !SavedInventoryCharacterId.IsEmpty())
	{
		ServerApi->SaveInventory(SavedInventoryCharacterId, VaesenInventorySave::ToJson(*this));
	}
}

void AVaesenPlayerCharacter::ApplyCharacterAppearance()
{
	if (!HasAuthority())
	{
		return;
	}
	const AVaesenPlayerState* const State = GetPlayerState<AVaesenPlayerState>();
	FVaesenAppearance Look = State ? State->GetCharacterAppearance() : FVaesenAppearance();
	const int32 TestSeed = VaesenPlayerCharacter::CVarTestAppearance.GetValueOnGameThread();
	if (!Look.IsSet() && (!State || State->GetCharacterId().IsEmpty()) && TestSeed != 0)
	{
		Look = MakeFallbackAppearance((uint32)TestSeed);
	}
	if (Look.IsSet())
	{
		Appearance->SetAppearance(Look);
	}
}

void AVaesenPlayerCharacter::ApplyGeneratedAppearance(uint32 Seed)
{
	if (HasAuthority())
	{
		Appearance->SetAppearance(MakeFallbackAppearance(Seed));
	}
}

FVaesenAppearance AVaesenPlayerCharacter::MakeFallbackAppearance(uint32 Seed)
{
	const UDataTable* const Presets = UVaesenSettings::Get()->AppearancePresets.LoadSynchronous();
	const FName Sex = (Seed & 1) ? TEXT("male") : TEXT("female");
	FVaesenRandomAppearanceSettings Random;
	Random.bPlayerSelectableOnly = true;
	Random.SliderSpread = 0.3f;
	Random.MaxAge = 0.6f;
	for (const TPair<FName, const FVaesenAppearancePresetRow*>& Slider : UVaesenAppearanceLibrary::PresetsFor(Presets, EVaesenAppearancePresetKind::Slider, Sex, true))
	{
		Random.Sliders.Add(Slider.Key);
	}
	return UVaesenAppearanceLibrary::RandomAppearance(Presets, Sex, (int32)Seed, Random);
}

void AVaesenPlayerCharacter::HandleMetaHumanReady(AActor* InMetaHuman)
{
	MetaHuman = InMetaHuman;
	MetaHumanBody.Reset();

	// The mannequin keeps animating (movement, sockets, equipment) but isn't drawn: the MetaHuman shows the character.
	for (USkeletalMeshComponent* Part : GetBodyParts())
	{
		if (Part)
		{
			Part->SetVisibility(false);
		}
	}
	GetMesh()->VisibilityBasedAnimTickOption = EVisibilityBasedAnimTickOption::AlwaysTickPoseAndRefreshBones;

	// Its body copies the mannequin's pose through the retargeter (its face and grooms follow the body already).
	TArray<UPrimitiveComponent*> Primitives;
	InMetaHuman->GetComponents(Primitives);
	UIKRetargeter* const Retargeter = UVaesenSettings::Get()->MetaHumanRetargeter.LoadSynchronous();
	for (UPrimitiveComponent* Primitive : Primitives)
	{
		Primitive->SetCollisionEnabled(ECollisionEnabled::NoCollision);
		USkeletalMeshComponent* const Body = Primitive->GetFName() == TEXT("Body") ? Cast<USkeletalMeshComponent>(Primitive) : nullptr;
		if (Body && Retargeter)
		{
			if (!Cast<UVaesenRetargetAnimInstance>(Body->GetAnimInstance()))
			{
				Body->SetAnimInstanceClass(UVaesenRetargetAnimInstance::StaticClass());
			}
			MetaHumanBody = Body;
			if (UVaesenRetargetAnimInstance* const Retarget = Cast<UVaesenRetargetAnimInstance>(Body->GetAnimInstance()))
			{
				Retarget->SetSource(GetMesh(), Retargeter);
			}
		}
	}
	ApplyMetaHumanHeadView();
	if (IsBystander() && VaesenPlayerCharacter::CVarTendBystanders.GetValueOnGameThread())
	{
		// At once: it begins at its finest, with every hair drawn by itself.
		TendBystanderAt = 0.0f;
		TendBystander();
	}
}

void AVaesenPlayerCharacter::TendBystander()
{
	const float Now = GetWorld()->GetTimeSeconds();
	AActor* const Shown = MetaHuman.Get();
	USkeletalMeshComponent* const Body = MetaHumanBody.Get();
	if (!Shown || !Body || Now < TendBystanderAt)
	{
		return;
	}
	TendBystanderAt = Now + 0.1f;

	const APlayerController* const Player = GetWorld()->GetFirstPlayerController();
	const float Distance = Player && Player->PlayerCameraManager ? (float)FVector::Dist(Player->PlayerCameraManager->GetCameraLocation(), GetActorLocation()) : 0.0f;
	const bool bSeen = Body->GetLastRenderTimeOnScreen() > Now - 0.4f;
	const bool bNear = Distance < BystanderNear;

	// How often it moves its limbs: each frame close by, less often far off, hardly at all where nobody sees it, and
	// less for one that stands still. It still goes along its way as smoothly as ever.
	const bool bStill = GetVelocity().IsNearlyZero(5.0f);
	const float Interval = !bSeen ? 0.25f
		: Distance < (bStill ? BystanderNear : BystanderSmooth) ? 0.0f
		: Distance < 2.0f * BystanderSmooth ? (bStill ? 1.0f / 15.0f : 1.0f / 30.0f) : (bStill ? 1.0f / 8.0f : 1.0f / 15.0f);
	TInlineComponentArray<USkeletalMeshComponent*> Meshes(Shown);
	Meshes.Add(GetMesh());
	for (USkeletalMeshComponent* const Part : Meshes)
	{
		if (Part->GetComponentTickInterval() != Interval)
		{
			Part->SetComponentTickIntervalAndCooldown(Interval);
		}
		if (Part != GetMesh() && Part->GetDisablePostProcessBlueprint() == bNear)
		{
			// The face rig and the body's correctives.
			Part->SetDisablePostProcessBlueprint(!bNear);
		}
	}
	// Every lock of hair is drawn by itself, lashes and down too: what is too small to be seen is not drawn, and hair
	// throws its own shadow close by only.
	TInlineComponentArray<UGroomComponent*> Grooms(Shown);
	for (UGroomComponent* const Groom : Grooms)
	{
		const FString Name = Groom->GetName();
		const float Until = Name == TEXT("Eyelashes") || Name == TEXT("Fuzz") ? BystanderNear : Name == TEXT("Eyebrows") ? BystanderSmooth : Name == TEXT("Hair") ? MAX_flt : 2.0f * BystanderSmooth;
		Groom->SetVisibility(Distance < Until);
		Groom->SetCastShadow(bNear);
	}
	if (ULODSyncComponent* const Detail = Shown->FindComponentByClass<ULODSyncComponent>())
	{
		Detail->MinLOD = bNear ? 1 : 2;
	}
}

void AVaesenPlayerCharacter::ApplyMetaHumanHeadView()
{
	AActor* const Shown = MetaHuman.Get();
	if (!Shown || !IsLocallyControlled())
	{
		return;
	}
	TArray<UPrimitiveComponent*> Primitives;
	Shown->GetComponents(Primitives);
	for (UPrimitiveComponent* Primitive : Primitives)
	{
		// The face and what grows on it (hair, brows, lashes, facial hair are grooms attached to the face).
		const bool bHead = Primitive->GetFName() == TEXT("Face") || (Primitive->IsA<UGroomComponent>() && Primitive->GetAttachParent()
			&& Primitive->GetAttachParent()->GetFName() == TEXT("Face"));
		if (bHead)
		{
			Primitive->SetRenderInMainPass(!bFirstPerson);
			Primitive->SetRenderInDepthPass(!bFirstPerson);
		}
	}
}

void AVaesenPlayerCharacter::ApplyViewMode()
{
	// Everyone (owner, server, other players): in first person the body turns with the view, otherwise it turns
	// toward where it walks. Must match on owner and server for movement to replicate smoothly.
	// A rider's body never turns with the view: the horse turns toward where it is ridden.
	// Nor does an NPC's, which has no view.
	const bool bBodyTurnsWithView = bFirstPerson && !MountState.Horse && !IsNpc();
	bUseControllerRotationYaw = bBodyTurnsWithView;
	GetCharacterMovement()->bOrientRotationToMovement = !bBodyTurnsWithView;

	if (!IsLocallyControlled())
	{
		return;
	}

	// Owner only: in first person the head, and whatever is worn over it, isn't drawn for this camera (the torso's
	// neck is closed, so there's no hole) but keeps casting its shadow. Its depth must go too: the camera sits inside
	// the head, and depth alone would black out the view. Everyone else keeps seeing the head.
	for (USkeletalMeshComponent* HeadLayer : { HeadMesh.Get(), HeadOverMesh.Get() })
	{
		if (HeadLayer)
		{
			HeadLayer->SetRenderInMainPass(!bFirstPerson);
			HeadLayer->SetRenderInDepthPass(!bFirstPerson);
		}
	}
	ApplyMetaHumanHeadView();
	if (!bFirstPerson)
	{
		FollowCamera->SetRelativeLocation(FVector::ZeroVector);
	}
	FollowCamera->bUsePawnControlRotation = bFirstPerson;

	// Limit looking down in first person; the camera manager applies it to the view (and the control rotation).
	const APlayerController* PlayerController = Cast<APlayerController>(GetController());
	if (APlayerCameraManager* CameraManager = PlayerController ? PlayerController->PlayerCameraManager.Get() : nullptr)
	{
		CameraManager->ViewPitchMin = bFirstPerson ? FirstPersonMinPitch : GetDefault<APlayerCameraManager>()->ViewPitchMin;
	}
}

// --- Riding ---

float AVaesenPlayerCharacter::GetServerTime() const
{
	const AGameStateBase* const GameState = GetWorld()->GetGameState();
	return GameState ? (float)GameState->GetServerWorldTimeSeconds() : GetWorld()->GetTimeSeconds();
}

UVaesenRidingAnimInstance* AVaesenPlayerCharacter::GetRidingAnimInstance() const
{
	return bMountApplied ? Cast<UVaesenRidingAnimInstance>(GetMesh()->GetAnimInstance()) : nullptr;
}

USkeletalMeshComponent* AVaesenPlayerCharacter::GetVisibleBody() const
{
	USkeletalMeshComponent* const Shown = MetaHumanBody.Get();
	return Shown ? Shown : GetMesh();
}

bool AVaesenPlayerCharacter::MountHorse(AVaesenHorse* Horse)
{
	if (!HasAuthority() || !Horse || MountState.Horse || IsSeated() || Horse->IsRidden() || !GetCharacterMovement()->IsMovingOnGround())
	{
		return false;
	}

	// From the side the character stands on.
	const float HalfHeight = GetCapsuleComponent()->GetScaledCapsuleHalfHeight();
	const FVector StoodFeet = GetActorLocation() - FVector(0.0f, 0.0f, HalfHeight);
	const bool bRightSide = FVector::DotProduct(GetActorLocation() - Horse->GetActorLocation(), Horse->GetActorRightVector()) > 0.0f;

	// The character goes to where the horse stands and faces its way; the horse then goes under the character.
	const FVector Seat = Horse->GetActorLocation() + FVector(0.0f, 0.0f, HalfHeight - Horse->GetCapsuleComponent()->GetScaledCapsuleHalfHeight());
	const float Yaw = Horse->GetActorRotation().Yaw;
	Horse->SetActorEnableCollision(false);
	GetCharacterMovement()->StopMovementImmediately();
	SetActorLocationAndRotation(Seat, FRotator(0.0f, Yaw, 0.0f), false, nullptr, ETeleportType::TeleportPhysics);
	ClientFace(Yaw);

	// The climb begins beside the horse; the body is eased there from where the character stood.
	FVector StartOffset = FVector::ZeroVector;
	if (const UAnimSequence* const Climb = Horse->GetMountAnimation(bRightSide))
	{
		FTransform Root;
		Climb->GetBoneTransform(Root, FSkeletonPoseBoneIndex(0), FAnimExtractContext(0.0), false);
		StartOffset = GetMesh()->GetComponentTransform().InverseTransformPosition(StoodFeet) - Root.GetTranslation();
		StartOffset.Z = 0.0f;
	}

	MountState.Horse = Horse;
	MountState.Phase = EVaesenRidePhase::Riding;
	MountState.bRightSide = bRightSide;
	MountState.PhaseStartTime = GetServerTime();
	MountState.StartOffset = StartOffset;
	ApplyMount();
	return true;
}

void AVaesenPlayerCharacter::ClientFace_Implementation(float Yaw)
{
	SetActorRotation(FRotator(0.0f, Yaw, 0.0f), ETeleportType::TeleportPhysics);
}

FTransform AVaesenPlayerCharacter::GetDismountLanding(const AVaesenHorse* Horse, bool bRightSide) const
{
	// Where the climb down ends (or the climb up begins); in the mesh's space +X is the character's left.
	FTransform Root(FVector(bRightSide ? -Horse->DismountDistance : Horse->DismountDistance, 0.0f, 0.0f));
	if (const UAnimSequence* const Down = Horse->GetDismountAnimation(bRightSide))
	{
		Down->GetBoneTransform(Root, FSkeletonPoseBoneIndex(0), FAnimExtractContext((double)Down->GetPlayLength()), false);
	}
	else if (const UAnimSequence* const Up = Horse->GetMountAnimation(bRightSide))
	{
		Up->GetBoneTransform(Root, FSkeletonPoseBoneIndex(0), FAnimExtractContext(0.0), false);
	}
	return Root * GetMesh()->GetComponentTransform();
}

bool AVaesenPlayerCharacter::HasRoomToLand(const AVaesenHorse* Horse, const FTransform& Landing) const
{
	const float HalfHeight = GetCapsuleComponent()->GetScaledCapsuleHalfHeight();
	const float Radius = bMountApplied ? OnFootCapsuleRadius : GetCapsuleComponent()->GetScaledCapsuleRadius();
	const FVector Centre = Landing.GetLocation() + FVector(0.0f, 0.0f, HalfHeight + 2.0f);
	FCollisionQueryParams Params(SCENE_QUERY_STAT(VaesenDismount), false, this);
	Params.AddIgnoredActor(Horse);
	FHitResult Between;
	return !GetWorld()->LineTraceSingleByChannel(Between, GetActorLocation(), Centre, ECC_Visibility, Params)
		&& !GetWorld()->OverlapBlockingTestByChannel(Centre, FQuat::Identity, ECC_Pawn, FCollisionShape::MakeCapsule(Radius, HalfHeight), Params);
}

void AVaesenPlayerCharacter::Dismount(bool bAtOnce)
{
	AVaesenHorse* const Horse = MountState.Horse;
	if (!HasAuthority() || !Horse)
	{
		return;
	}
	if (bAtOnce)
	{
		FinishDismount();
		return;
	}

	// Not twice, and not before the climb on is done.
	const UVaesenCharacterMovementComponent* const Riding = Cast<UVaesenCharacterMovementComponent>(GetCharacterMovement());
	if (MountState.Phase != EVaesenRidePhase::Riding || (Riding && Riding->IsRideLocked()))
	{
		return;
	}

	// Down on the left (the side one mounts from) if there is room, else the right; with room on neither, off in place.
	bool bRightSide = false;
	bool bRoom = HasRoomToLand(Horse, GetDismountLanding(Horse, false));
	if (!bRoom)
	{
		bRightSide = true;
		bRoom = HasRoomToLand(Horse, GetDismountLanding(Horse, true));
	}
	const UAnimSequence* const Climb = bRoom ? Horse->GetDismountAnimation(bRightSide) : nullptr;
	MountState.bRightSide = bRoom && bRightSide;
	if (!Climb)
	{
		FinishDismount();
		return;
	}

	MountState.Phase = EVaesenRidePhase::Dismounting;
	MountState.PhaseStartTime = GetServerTime();
	MountState.StartOffset = FVector::ZeroVector;
	ApplyMount();
	GetWorldTimerManager().SetTimer(DismountTimer, this, &AVaesenPlayerCharacter::FinishDismount, Climb->GetPlayLength(), false);
}

void AVaesenPlayerCharacter::FinishDismount()
{
	AVaesenHorse* const Horse = MountState.Horse;
	if (!HasAuthority() || !Horse)
	{
		return;
	}
	GetWorldTimerManager().ClearTimer(DismountTimer);

	// Where the climb down put the character's feet. (Worked out while still seated: the horse may have drifted on.)
	const FTransform Landing = GetDismountLanding(Horse, MountState.bRightSide);
	const bool bRoom = HasRoomToLand(Horse, Landing);

	MountState = FVaesenMountState();
	ApplyMount();
	GetCharacterMovement()->StopMovementImmediately();

	if (bRoom)
	{
		// The mesh faces a quarter turn off the character, and stands at the capsule's foot.
		const float Yaw = Landing.Rotator().Yaw + 90.0f;
		const FVector Location = Landing.GetLocation() - FVector(0.0f, 0.0f, GetMesh()->GetRelativeLocation().Z);
		SetActorLocationAndRotation(Location, FRotator(0.0f, Yaw, 0.0f), false, nullptr, ETeleportType::TeleportPhysics);
		ClientFace(Yaw);
	}
}

void AVaesenPlayerCharacter::ServerDismount_Implementation()
{
	Dismount();
}

void AVaesenPlayerCharacter::OnRep_MountState()
{
	ApplyMount();
}

void AVaesenPlayerCharacter::ApplyMount()
{
	UVaesenCharacterMovementComponent* const Movement = Cast<UVaesenCharacterMovementComponent>(GetCharacterMovement());
	USkeletalMeshComponent* const Body = GetMesh();
	AVaesenHorse* const Horse = MountState.Horse;

	// Off what it sat on (which may itself be gone by now).
	AVaesenHorse* const Was = AppliedMount.Get();
	if (bMountApplied && (!Was || Horse != Was))
	{
		bMountApplied = false;
		AppliedMount.Reset();
		AppliedPhase = EVaesenRidePhase::OnFoot;
		GetWorldTimerManager().ClearTimer(RideLockTimer);
		if (Movement)
		{
			Movement->StopRiding();
		}
		BaseEyeHeight = OnFootEyeHeight;
		GetCapsuleComponent()->SetCapsuleRadius(OnFootCapsuleRadius);
		Body->SetAnimInstanceClass(OnFootAnimClass);
		if (Was)
		{
			Was->ReleaseRider(this);
			// The climb down ends closer to the horse than the two capsules allow.
			PartingHorse = Was;
			GetCapsuleComponent()->IgnoreActorWhenMoving(Was, true);
			Was->GetCapsuleComponent()->IgnoreActorWhenMoving(this, true);
		}
	}

	// Onto the new one. (The capsule stays on the ground: it is the horse's feet now. The body's own animation lifts
	// it into the saddle.)
	if (Horse && !bMountApplied)
	{
		bMountApplied = true;
		AppliedMount = Horse;
		AppliedPhase = EVaesenRidePhase::OnFoot;
		AppliedPhaseStart = -1.0f;

		OnFootEyeHeight = BaseEyeHeight;
		BaseEyeHeight += Horse->RiderRaise;

		OnFootCapsuleRadius = GetCapsuleComponent()->GetUnscaledCapsuleRadius();
		if (Horse->MountedCapsuleRadius > OnFootCapsuleRadius)
		{
			GetCapsuleComponent()->SetCapsuleRadius(FMath::Min(Horse->MountedCapsuleRadius, GetCapsuleComponent()->GetUnscaledCapsuleHalfHeight()));
		}

		OnFootAnimClass = Body->GetAnimClass();
		Body->SetAnimInstanceClass(UVaesenRidingAnimInstance::StaticClass());
		if (UVaesenRidingAnimInstance* const Seated = Cast<UVaesenRidingAnimInstance>(Body->GetAnimInstance()))
		{
			Seated->SetAnimations(Horse->RiderLocomotion, Horse->RiderIdle);
			Seated->SetSeatHeight(Horse->SeatHeight);
		}

		if (Movement)
		{
			Movement->StartRiding(Horse->Movement);
		}
		Horse->AcceptRider(this);
	}

	// The climb on, or down: from the moment the server began it.
	if (bMountApplied && Horse && (AppliedPhase != MountState.Phase || AppliedPhaseStart != MountState.PhaseStartTime))
	{
		AppliedPhase = MountState.Phase;
		AppliedPhaseStart = MountState.PhaseStartTime;

		const bool bGettingOff = MountState.Phase == EVaesenRidePhase::Dismounting;
		UAnimSequence* const Climb = bGettingOff ? Horse->GetDismountAnimation(MountState.bRightSide) : Horse->GetMountAnimation(MountState.bRightSide);
		const float Length = Climb ? Climb->GetPlayLength() : 0.0f;
		const float Elapsed = FMath::Max(GetServerTime() - MountState.PhaseStartTime, 0.0f);
		UVaesenRidingAnimInstance* const Seated = Cast<UVaesenRidingAnimInstance>(Body->GetAnimInstance());

		GetWorldTimerManager().ClearTimer(RideLockTimer);
		const bool bClimbing = bGettingOff || Elapsed < Length;
		if (Movement)
		{
			Movement->SetRideLocked(bClimbing);
		}
		if (bGettingOff)
		{
			// Held on its last frame until the server says the character is off.
			if (Seated && Climb)
			{
				Seated->PlayOneShot(Climb, FMath::Min(Elapsed, Length), true);
			}
		}
		else if (bClimbing)
		{
			if (Seated)
			{
				Seated->PlayOneShot(Climb, Elapsed, false, MountState.StartOffset);
			}
			GetWorldTimerManager().SetTimer(RideLockTimer, FTimerDelegate::CreateWeakLambda(this, [this]
			{
				if (UVaesenCharacterMovementComponent* const Riding = Cast<UVaesenCharacterMovementComponent>(GetCharacterMovement()))
				{
					Riding->SetRideLocked(false);
				}
			}), Length - Elapsed, false);
		}
	}

	ApplyViewMode();
}

bool AVaesenPlayerCharacter::CanJumpInternal_Implementation() const
{
	// In the saddle the horse jumps (the movement component makes the jump the mount's); not while climbing on or off.
	return (!MountState.Horse || MountState.Phase == EVaesenRidePhase::Riding) && Super::CanJumpInternal_Implementation();
}

void AVaesenPlayerCharacter::BeginGallop()
{
	if (UVaesenCharacterMovementComponent* const Movement = Cast<UVaesenCharacterMovementComponent>(GetCharacterMovement()))
	{
		Movement->SetWantsGallop(true);
	}
}

void AVaesenPlayerCharacter::EndGallop()
{
	if (UVaesenCharacterMovementComponent* const Movement = Cast<UVaesenCharacterMovementComponent>(GetCharacterMovement()))
	{
		Movement->SetWantsGallop(false);
	}
}

void AVaesenPlayerCharacter::ToggleWalk()
{
	UVaesenCharacterMovementComponent* const Movement = Cast<UVaesenCharacterMovementComponent>(GetCharacterMovement());
	if (Movement && Movement->IsRiding())
	{
		Movement->ToggleWalk();
	}
}
