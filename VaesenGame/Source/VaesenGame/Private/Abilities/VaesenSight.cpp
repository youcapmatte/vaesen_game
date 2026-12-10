#include "Abilities/VaesenSight.h"

#include "Abilities/VaesenAttributeSet.h"
#include "Abilities/VaesenRulesSettings.h"
#include "Abilities/VaesenVitalsComponent.h"
#include "Characters/VaesenBaseCharacter.h"

float UVaesenSightLibrary::GetSightGap(const AVaesenBaseCharacter* Observer, const AActor* Target)
{
	const UVaesenGlamourComponent* const Glamour = Target ? Target->FindComponentByClass<UVaesenGlamourComponent>() : nullptr;
	return Glamour && Observer && Observer->GetAttributes() ? Glamour->GlamourStrength - Observer->GetAttributes()->GetSight() : 0.0f;
}

bool UVaesenSightLibrary::HasRequiredSight(const AVaesenBaseCharacter* Observer, const AActor* Target)
{
	const UVaesenGlamourComponent* const Glamour = Target ? Target->FindComponentByClass<UVaesenGlamourComponent>() : nullptr;
	return !Glamour || (Observer && Observer->GetAttributes() && Observer->GetAttributes()->GetSight() >= Glamour->RequiredSight);
}

bool UVaesenSightLibrary::UseSight(AVaesenBaseCharacter* Observer, const AActor* Target)
{
	if (!Observer || !Observer->HasAuthority() || !Observer->GetVitals() || !HasRequiredSight(Observer, Target) || !Observer->GetVitals()->CanDoDelicateTask())
	{
		return false;
	}
	const UVaesenRulesSettings* const Rules = UVaesenRulesSettings::Get();
	const float Gap = GetSightGap(Observer, Target);
	Observer->GetVitals()->LoseComposure(Rules->SightComposureCost + Rules->SightComposureCostPerGap * FMath::Max(0.0f, Gap));
	return Gap <= 0.0f;
}
