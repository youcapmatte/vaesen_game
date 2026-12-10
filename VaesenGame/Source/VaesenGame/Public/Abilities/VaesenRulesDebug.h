#pragma once

#include "CoreMinimal.h"

class AVaesenPlayerCharacter;

/**
 * The rules' debug overlay: the character's attributes, pools, pain, states and skills, on screen while the console
 * variable Vaesen.ShowStats is 1. Development builds only; in Shipping it is not there at all.
 *
 * And the console command Vaesen.Rules, which asks the server to do something to the player's own character:
 *
 *   Vaesen.Rules injure SprainLeg [Leg.Left]     give the injury (an id from Project Settings > Vaesen Rules > Injuries)
 *   Vaesen.Rules hit bullet 2 [thigh_l]          as if hit: melee, blunt or bullet, with that damage, on that bone
 *   Vaesen.Rules fall 600                        as if landed from that height (cm)
 *   Vaesen.Rules hazard fire 60                  fire or cold of that difficulty
 *   Vaesen.Rules stamina 10 | composure 10       set the pool
 *   Vaesen.Rules frighten 2                      a fright of Fear 1 to 3
 *   Vaesen.Rules treat | surgery | stopbleeding  treat every injury
 *   Vaesen.Rules time 1440                       let that many in-world minutes pass for the injuries
 *   Vaesen.Rules down | stabilise | heal         go down, be stabilised, lose every injury
 *
 * The server obeys in the editor, and elsewhere only where bAllowRulesDebugCommands is set in its Vaesen Rules.
 */
namespace VaesenRulesDebug
{
	/** Each frame, for the local player's own character. */
	void DrawOverlay(const AVaesenPlayerCharacter& Character);

	/** Server: does what Command asks to Character, if this server allows it. */
	void Run(AVaesenPlayerCharacter& Character, const FString& Command);
}
