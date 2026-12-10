#pragma once

#include "CoreMinimal.h"
#include "Components/ActorComponent.h"
#include "GameplayTagContainer.h"
#include "VaesenSkillComponent.generated.h"

USTRUCT(BlueprintType)
struct FVaesenSkillValue
{
	GENERATED_BODY()

	UPROPERTY(BlueprintReadOnly, Category = "Skill")
	FGameplayTag Skill;

	/** 0 to 100. */
	UPROPERTY(BlueprintReadOnly, Category = "Skill")
	int32 Value = 0;
};

/**
 * An investigator's skills: 0 to 100 each, by tag (Skill.Logic.Medicine), from its record. Not gameplay attributes,
 * so the attribute set stays small. A skill the record does not name is 0. Known on the server and to the
 * investigator's own player.
 */
UCLASS(ClassGroup = (Vaesen), meta = (BlueprintSpawnableComponent))
class VAESENGAME_API UVaesenSkillComponent : public UActorComponent
{
	GENERATED_BODY()

public:
	UVaesenSkillComponent();

	virtual void GetLifetimeReplicatedProps(TArray<FLifetimeProperty>& OutLifetimeProps) const override;

	UFUNCTION(BlueprintPure, Category = "Vaesen|Skills")
	int32 GetSkill(FGameplayTag Skill) const;

	/** Server. Clamped to 0 to 100. */
	UFUNCTION(BlueprintCallable, BlueprintAuthorityOnly, Category = "Vaesen|Skills")
	void SetSkill(FGameplayTag Skill, int32 Value);

	/** Server: these and no others. */
	void SetSkills(const TMap<FGameplayTag, int32>& InSkills);

	const TArray<FVaesenSkillValue>& GetSkills() const { return Skills; }

private:
	UPROPERTY(Replicated)
	TArray<FVaesenSkillValue> Skills;
};
