
# FourSquare VR — Sprint 1

FourSquare VR is a virtual reality recreation of the traditional Four Square game, developed for Meta Quest using Unity. The goal of the project is to create an interactive multiplayer VR experience where players can enter a Four Square court, interact with the ball using VR controllers, and create or join rooms to play with other players.

The project is developed using **Unity 6.3 LTS (6000.3.23f1)** with the **XR Interaction Toolkit** and is currently targeting **Meta Quest 3 / Android**.

## Getting Started

Open the project in Unity and load:

`Assets/Scenes/MainScene.unity`

The Main Scene contains the current VR player setup, Four Square environment, start-screen interface, game-state management, and gameplay components.

For headset testing, connect a Meta Quest device with Developer Mode and USB debugging enabled, switch the Unity build platform to Android, and use **Build and Run**.

## VR Controls and Interaction

The player uses the Quest controllers to interact with the VR environment.

Controller interactions currently include pointing at and selecting world-space UI elements and interacting with gameplay objects. The project also includes the foundation for ball interaction and physics-based Four Square gameplay.

Unnecessary locomotion actions such as jumping and joystick-based movement/rotation have been removed from the current player setup so that players remain oriented toward the Four Square court during gameplay.

## Start Screen and Room Creation

Sprint 1 introduces a VR start-screen interface with the following options:

- **Create Room**
- **Join Room**
- **Quit**

The Create Room and Join Room interfaces include Back navigation to return to the main start screen.

Selecting **Create Room** generates a random four-letter room code, such as `FRJE`. Generated codes are checked against codes already generated during the current session to prevent local duplicates.

The current room-code implementation is local. Multiplayer room registration and validation across different Quest devices will be integrated with the networking system in a later sprint.

Fusion networking is available for gameplay in the City scene. In Unity, run **FourSquare > Configure Fusion Gameplay** once to bake the XR player and ball prefabs, register them with Fusion, and add/configure the game manager and session bootstrap on the City court. Run this setup again if the City popup reports that no `GameStateManager` exists. The scene joins the shared session `FourSquareVR` automatically, with a four-player limit. All devices must use this same session name and load the City scene. In the court popup, aim either controller ray at a button to highlight it, then squeeze that controller's trigger. Any joined player can start the game: players are assigned King, Queen, Jack, and Peasant in Fusion join order, and the single shared ball drops into the King's square. **Exit Court** returns the player to the floor beside the court. The Create Room and Join Room panels are not yet connected to Fusion; they remain unchanged.

### Solo practice court

1. Open `Assets/Scenes/City.unity` and select **Solo Practice Court** in the Hierarchy. If it is missing, choose **FourSquare > Add Solo Practice Court**.
2. Move the object to a clear, level area away from the main court. Keep its scale at `(1, 1, 1)` and its Y axis upright. The cyan gizmo shows the court footprint.
3. For a solo session, enable **Move Local Player To Practice On Start**. Disable it before normal multiplayer sessions. Adjust **First Serve Delay** and **Auto Serve Interval** as needed; save the scene.
4. Enter City through the normal room flow. The local rig moves to the green practice square; the court, ball, and status board are created at runtime. Start the main game only when you want to return to the main court.

The practice ball and rules are local and do not use the main game manager. A valid return lands in another practice square, then the next auto-serve starts after the point reset delay. Guided returns bias aim and speed toward a valid opposing square, so they cannot reliably be aimed at a line, out of bounds, or back into the player's own square to deliberately test those faults.

The tuning panel is generated beside the practice court at runtime. Aim either tracked controller at its buttons and press the trigger; **Copy / Log Values** writes the settings to the Unity log and the platform clipboard when available. The three presets and **Reset Defaults** affect practice only. Turn on **Auto rally** to have the opposing square return a valid shot instead of ending the point. Spread, edge margin, aim sensitivity, serve interval and auto rally are practice-only; copy restitution, flight multiplier, apex height, gravity scale and hit radius into the corresponding ball controller Inspector fields to try them on the main or test ball.

The arc apex is measured above the higher of the launch and landing points. Restitution scales vertical rebound **velocity**, so rebound height scales with its square. For example, a 1.25 m serve, 0.75 m arc and 0.60 restitution produce an approximately 2 m incoming apex and 0.86 m rebound apex at the ball centre under ideal conditions. There is no artificial bounce-height boost. Flight multiplier scales time locally for that ball: its effective gravity is `Physics.gravity * gravityScale * flightMultiplier²`, keeping the target and arc consistent. Practice gravity and flight changes apply on the next launch; restitution and hit radius update during the rally. Flight-time limits can constrain the requested apex.

The project defines `FourSquareBall` and `FourSquarePlayer` layers. Ball controllers put their ball on `FourSquareBall`, Fusion-player and standalone XR Origin colliders are assigned to `FourSquarePlayer`, and ball collisions with that layer and the existing UI, Head and LocalHead layers are disabled at runtime. Tracked hand markers remain on their own layers for hit detection. Leave court surfaces on a layer that collides with `FourSquareBall`; custom player or UI colliders outside those hierarchies need one of the excluded layers.

On the main court, one active player can rally across all four squares without an elimination on an in-bounds bounce; the ball resets when it leaves the court. With two or more players normal faults apply and lower unoccupied squares are inactive. Square 4 (King) is northwest, Square 3 (Queen) northeast, Square 2 (Jack) southwest, and Square 1 (Peasant) southeast. The four-player room cap remains unchanged.

## Game State and Environment

Sprint 1 establishes the initial architecture required for Four Square gameplay.

The project includes a `GameStateManager` and supporting game-state types for tracking gameplay information. Graybox environments and the Four Square court have also been created to provide the foundation for gameplay development and testing.

Ball hit, bounce, and physics mechanics have been developed as part of the initial gameplay interaction system.

## Sprint 1 Progress

During Sprint 1, the team focused on building the core VR foundation required for future multiplayer gameplay. Work completed during the sprint includes the initial VR scene and controller input, VR start-screen UI, Create Room and Join Room navigation, game-state management, graybox environments and Four Square court development, and initial ball hit and bounce mechanics.

Additional Sprint 1 work includes integrating the gameplay ball into the main scene, developing the end-screen UI as a separate scene, and implementing four-letter room-code generation for the Create Room workflow.

## Current Development

The project currently provides the foundation for the complete Four Square gameplay loop:

`Start Screen → Create/Join Room → Four Square Game → End Screen`

Some parts of this flow are still under development and integration. In particular, the start-screen room panels do not yet select or create Fusion sessions, and generated room codes are not connected to a shared multiplayer room registry.

## Next Steps

Future development will focus on connecting room creation and room-code entry to the multiplayer networking system, allowing multiple Quest users to join the same room, completing the player lobby flow, integrating the start/game/end scenes, and continuing development of the full Four Square gameplay experience.



| Team Member   | Major(s) | Relevant Skills | Responsibilities |
| -------- | ------- | ------- | ------- | 
| Helen Wu  | CS/Math | 3D modeling, Figma, Full-stack Development, Godot | Develop game assets, Backend development, Git repo manager |
| Alfred Tapia | CS | VR, 3D modeling, Git, Full-stack Development | Develop game assets, Networking, Backend development |
| Gwen Goetz | Vocal Performance | Git, Backend Development, Sound Design | Story/task management, Backend development, Networking |
| Sreepriya Damuluru | CS | Full-stack Development, Git,  | Spring update submissions, Backend development |

Four Square is a multiplayer playground game where four players are attempting to reach the highest level square (King). Players will be hitting a ball back and forth across the court, and they are avoiding elimination from missing the ball or hitting it out. 
