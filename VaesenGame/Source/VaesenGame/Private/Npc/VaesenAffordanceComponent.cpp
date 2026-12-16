#include "Npc/VaesenAffordanceComponent.h"

#include "Characters/VaesenBaseCharacter.h"

bool UVaesenAffordanceComponent::CanPerform(const AVaesenBaseCharacter& Npc) const
{
	const AVaesenBaseCharacter* const Current = User.Get();
	return (!Current || Current == &Npc) && (!CheckObject.IsBound() || CheckObject.Execute(Npc));
}

bool UVaesenAffordanceComponent::Reserve(AVaesenBaseCharacter& Npc)
{
	if (!CanPerform(Npc))
	{
		return false;
	}
	User = &Npc;
	return true;
}

void UVaesenAffordanceComponent::Release(const AVaesenBaseCharacter& Npc)
{
	if (User.Get() == &Npc)
	{
		User.Reset();
	}
}

bool UVaesenAffordanceComponent::Perform(AVaesenBaseCharacter& Npc)
{
	return CanPerform(Npc) && (!ActOnObject.IsBound() || ActOnObject.Execute(Npc));
}
