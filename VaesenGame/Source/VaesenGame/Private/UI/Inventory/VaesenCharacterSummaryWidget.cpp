#include "UI/Inventory/VaesenCharacterSummaryWidget.h"

#include "Abilities/VaesenAttributeSet.h"
#include "AbilitySystemComponent.h"
#include "Blueprint/WidgetTree.h"
#include "Characters/VaesenPlayerCharacter.h"
#include "Components/PanelWidget.h"
#include "Components/TextBlock.h"
#include "Core/VaesenSessionSubsystem.h"
#include "Engine/GameInstance.h"
#include "GameFramework/PlayerState.h"
#include "UI/Nexus/NexusWidgets.h"

void UVaesenCharacterSummaryWidget::NativeConstruct()
{
	Super::NativeConstruct();

	if (NameText)
	{
		FString Name;
		if (const UGameInstance* GameInstance = GetGameInstance())
		{
			if (const UVaesenSessionSubsystem* Session = GameInstance->GetSubsystem<UVaesenSessionSubsystem>())
			{
				Name = Session->GetSelectedCharacter().Name;
			}
		}
		if (Name.IsEmpty())
		{
			if (const APlayerState* PlayerState = GetOwningPlayerState())
			{
				Name = PlayerState->GetPlayerName();
			}
		}
		NameText->SetText(FText::FromString(Name));
	}

	Unbind();
	Rows.Reset();
	if (AttributesBox)
	{
		AttributesBox->ClearChildren();
	}

	const AVaesenPlayerCharacter* Character = GetOwningPlayerPawn<AVaesenPlayerCharacter>();
	UAbilitySystemComponent* AbilitySystem = Character ? Character->GetAbilitySystemComponent() : nullptr;
	if (!AbilitySystem || !AttributesBox)
	{
		return;
	}

	BoundAbilitySystem = AbilitySystem;
	for (const TPair<FGameplayTag, FGameplayAttribute>& Attribute : UVaesenAttributeSet::CoreAttributes())
	{
		UNexusStatRow* Row = WidgetTree->ConstructWidget<UNexusStatRow>();
		Row->SetStat(FText::FromString(Attribute.Value.GetName()), FText::AsNumber(FMath::RoundToInt(AbilitySystem->GetNumericAttribute(Attribute.Value))));
		AttributesBox->AddChild(Row);
		Rows.Add(Row);
		AbilitySystem->GetGameplayAttributeValueChangeDelegate(Attribute.Value).AddUObject(this, &UVaesenCharacterSummaryWidget::HandleAttributeChanged);
	}
}

void UVaesenCharacterSummaryWidget::NativeDestruct()
{
	Unbind();
	Super::NativeDestruct();
}

void UVaesenCharacterSummaryWidget::Unbind()
{
	if (UAbilitySystemComponent* AbilitySystem = BoundAbilitySystem.Get())
	{
		for (const TPair<FGameplayTag, FGameplayAttribute>& Attribute : UVaesenAttributeSet::CoreAttributes())
		{
			AbilitySystem->GetGameplayAttributeValueChangeDelegate(Attribute.Value).RemoveAll(this);
		}
	}
	BoundAbilitySystem.Reset();
}

void UVaesenCharacterSummaryWidget::HandleAttributeChanged(const FOnAttributeChangeData& Change)
{
	const TArray<TPair<FGameplayTag, FGameplayAttribute>>& Attributes = UVaesenAttributeSet::CoreAttributes();
	for (int32 Index = 0; Index < Attributes.Num() && Index < Rows.Num(); ++Index)
	{
		if (Attributes[Index].Value == Change.Attribute)
		{
			Rows[Index]->SetStat(FText::FromString(Change.Attribute.GetName()), FText::AsNumber(FMath::RoundToInt(Change.NewValue)));
		}
	}
}
