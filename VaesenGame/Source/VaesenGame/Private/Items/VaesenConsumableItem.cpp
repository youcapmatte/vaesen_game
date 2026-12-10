#include "Items/VaesenConsumableItem.h"

#include "AbilitySystemComponent.h"
#include "Abilities/VaesenConditions.h"
#include "Abilities/VaesenInjuryComponent.h"
#include "Abilities/VaesenRulesSettings.h"
#include "Characters/VaesenPlayerCharacter.h"

#define LOCTEXT_NAMESPACE "VaesenItems"

UVaesenConsumableItem::UVaesenConsumableItem()
{
	UseActionText = LOCTEXT("ConsumableUse", "Consume");
	bStackable = true;
	MaxStackSize = 10;
}

#undef LOCTEXT_NAMESPACE

void UVaesenConsumableItem::Use_Implementation(AVaesenPlayerCharacter* Character)
{
	UAbilitySystemComponent* const AbilitySystem = Character && Character->HasAuthority() ? Character->GetAbilitySystemComponent() : nullptr;
	if (!AbilitySystem)
	{
		return;
	}
	for (const FVaesenItemEffect& Effect : Effects)
	{
		const FVaesenRemedy* const Remedy = UVaesenRulesSettings::Get()->FindRemedy(Effect.Effect);
		if (!Remedy)
		{
			continue;
		}
		if (Remedy->bStopsBleeding && Character->GetInjuries())
		{
			Character->GetInjuries()->StopBleeding();
		}
		const float Seconds = Effect.Duration > 0.0f ? Effect.Duration : Remedy->Seconds;
		if (Seconds > 0.0f && (!Remedy->Modifiers.IsEmpty() || !Remedy->GrantedTags.IsEmpty()))
		{
			TArray<FVaesenStatModifier> Modifiers = Remedy->Modifiers;
			for (FVaesenStatModifier& Modifier : Modifiers)
			{
				Modifier.Amount *= Effect.Magnitude;
			}
			VaesenConditions::Apply(*AbilitySystem, Modifiers, Remedy->GrantedTags, Seconds);
		}
	}
}
