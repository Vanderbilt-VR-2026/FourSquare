# FourSquare VR — Sprint 5

Sprint 5 .apk is here: https://vanderbilt365-my.sharepoint.com/shared?listurl=https%3A%2F%2Fvanderbilt365%2Dmy%2Esharepoint%2Ecom%2Fpersonal%2Falfred%5Fd%5Ftapia%5Fvanderbilt%5Fedu%2FDocuments&id=%2Fpersonal%2Falfred%5Fd%5Ftapia%5Fvanderbilt%5Fedu%2FDocuments%2FAttachments%2FFourSquare%2Eapk&parent=%2Fpersonal%2Falfred%5Fd%5Ftapia%5Fvanderbilt%5Fedu%2FDocuments%2FAttachments&ct=1796364995528&or=MON%2DNT%2DMail&cid=f368636f%2D174d%2D25ed%2D3c39%2D03ebb3485219&shareLink=1&ga=1. 

## 1. Project Overview

FourSquare VR is a multiplayer virtual reality recreation of the traditional Four Square playground game, developed using Unity for Meta Quest headsets.

The game allows up to four players to compete on a virtual Four Square court within a shared City environment. Players use their VR controllers to hit the ball, avoid gameplay faults, and advance through the rankings to reach the highest position, known as King.

The project combines VR interactions, Photon Fusion multiplayer networking, Photon Voice communication, physics-based gameplay, cartoon-style avatars, and a stylized virtual city environment.

### Gameplay Flow

**Start Screen → How To Play / Create or Join Room → Multiplayer Lobby → City Gameplay → End Screen → Play Again**

---

## 2. Sprint 5 Overview

During Sprint 5, the team focused on completing the core gameplay features, improving the multiplayer experience, resolving existing bugs, and refining the overall visual design of FourSquare VR.

Building on the implementations from previous sprints, the team worked toward delivering a more polished, interactive, and user-friendly multiplayer VR experience.

### Major Development Areas

- Real-time scoreboard and player ranking improvements.
- Cartoon-style player avatar implementation.
- Ball physics and gameplay rule refinements.
- Automatic background music ducking during voice communication.
- Multiplayer room validation and connection feedback.
- Automatic uppercase room codes.
- Room creation and joining loading animations.
- Interactive How To Play tutorial carousel.
- Improved controller instructions and gameplay guidance.
- Consistent UI fonts, colors, and button styling.
- Improved indicators above the Four Square court.
- End Scene environment and mesh enhancements.
- Multiplayer networking and gameplay bug fixes.
- Final project poster and demonstration preparation.
- Multiplayer testing on Meta Quest headsets.

---

## 3. Sprint 5 Implementations

### 3.1 Real-Time Scoreboard and Player Rankings

The scoreboard was enhanced to provide players with clear information about their performance throughout the game.

The scoreboard displays:

- Player names.
- Current player rankings.
- Time spent in each rank.
- Player scores.

The scoreboard updates during gameplay, allowing players to track their progress and compete for higher positions on the court.

These improvements provide a more engaging and competitive multiplayer experience.

### 3.2 Player Avatar Implementation

Cartoon-style avatars were introduced to improve player representation within the virtual environment.

The avatar implementation focuses on:

- Creating visually consistent player characters.
- Integrating avatars with VR player movement.
- Representing player head and hand movements.
- Synchronizing player representations across multiplayer sessions.
- Matching the visual style of the City environment.

The avatars help make multiplayer interactions feel more social and immersive.

### 3.3 Ball Physics and Gameplay Improvements

The team continued refining ball physics and court interactions to improve gameplay consistency.

These improvements focus on:

- Ball movement and collision detection.
- Controller-based ball interactions.
- Ball bounce behavior.
- Court boundary detection.
- Gameplay fault detection.
- Player ranking and court position changes.
- Ball reset and gameplay synchronization.

The ball also dynamically changes color depending on the court square it enters, providing immediate visual feedback during gameplay.

### 3.4 Automatic Music Ducking

Background music was improved to support clearer multiplayer voice communication.

During testing, background music sometimes made it difficult for players to hear one another. To address this issue, automatic music ducking was implemented.

The implementation includes:

- Detecting voice activity during multiplayer sessions.
- Automatically reducing background music volume when players speak.
- Restoring the original music volume when players stop speaking.
- Integrating audio volume control with the existing Unity Audio Mixer.

This improvement allows players to communicate more comfortably without manually adjusting the background music volume.

### 3.5 Multiplayer Room Feedback

The room creation and joining experience was enhanced to provide clearer feedback to players.

The implementation includes:

- Automatically converting room codes to uppercase while typing.
- Validating four-letter room codes.
- Displaying error messages for invalid room codes.
- Displaying feedback when a room cannot be joined.
- Providing loading feedback during room creation and joining.
- Preventing repeated connection requests while a connection is in progress.

These improvements make multiplayer room interactions more intuitive and help players understand connection-related issues.

### 3.6 Room Creation and Joining Animations

Loading animations were introduced to provide visual feedback while multiplayer connections are being established.

The Create Room button displays an animated **CREATING ROOM...** message, while the Join button displays **JOINING...**.

The original button labels are restored when the connection process finishes.

This improvement provides a more responsive user experience and maintains consistency with the existing Start Screen design.

### 3.7 Interactive How To Play Tutorial

The original How To Play panel was redesigned into an interactive four-page tutorial carousel.

The tutorial introduces players to the game in the following order:

**Page 1 — Create or Join a Room**

- Creating a multiplayer room.
- Sharing a four-letter room code with friends.
- Joining an existing multiplayer session.
- Entering the City environment.

**Page 2 — VR Controller Guide**

- Using the left thumbstick to move around the City.
- Holding the A button to start the game.
- Pressing the B button to show or hide room information.
- Holding the B button to exit the game.

**Page 3 — How to Hit the Ball**

- Using virtual hands and VR controllers to hit the ball.
- Aiming toward another player's square.
- Keeping the ball in play.
- Understanding the ball's dynamic color changes.

**Page 4 — Game Rules and Scoreboard**

- Understanding the Four Square court.
- Avoiding gameplay faults.
- Advancing through player rankings.
- Tracking rank, time in rank, and score.

The tutorial includes Previous, Next, and Back buttons, along with a dynamic page indicator.

A separate `TutorialCarousel.cs` script manages page navigation and visibility.

The tutorial was also updated to use the existing game fonts, colors, and button styles to maintain visual consistency.

### 3.8 User Interface and Visual Consistency

The team continued improving the user interface across different game scenes.

These improvements include:

- Consistent fonts and colors across menus.
- Improved button styling and positioning.
- More readable tutorial instructions.
- Improved room connection feedback.
- Refined UI layouts and screen transitions.
- Better visual consistency between the Start Screen and End Screen.

These changes aim to create a cohesive and accessible VR user experience.

### 3.9 Court Indicator Improvements

The indicator above the Four Square court was improved to provide clearer visual information to players.

The improvements focus on:

- Better indicator visibility.
- Improved positioning above the court.
- Clearer gameplay information.
- Improved readability within the VR environment.

These changes help players understand the current gameplay state while interacting with the court.

### 3.10 End Scene Enhancements

The End Scene was further improved by adding meshes and refining the environment.

The improvements focus on:

- Enhancing the visual appearance of the End Scene.
- Maintaining consistency with the overall game environment.
- Improving the presentation of end-game results.
- Supporting a smoother transition between gameplay and the end-game experience.

Players can view their results and choose to play again after completing a game.

### 3.11 Multiplayer Networking and Bug Fixes

The team continued addressing multiplayer and gameplay issues identified during previous sprints and headset testing.

Development efforts focused on:

- Multiplayer session reliability.
- Player and ball synchronization.
- Room creation and joining functionality.
- Court interactions and player positioning.
- Gameplay state transitions.
- UI interaction issues.
- Avatar and player representation.
- GitHub merge conflicts and feature integration.

Regular pull request reviews and collaborative testing helped the team integrate individual contributions into the shared project.

### 3.12 Final Project Poster and Demonstration

The team prepared a final project poster and demonstration materials to present the completed FourSquare VR experience.

The poster includes:

- Project concept and objectives.
- Design and user experience.
- Gameplay screenshots.
- VR controller interactions.
- Multiplayer networking and voice communication.
- Scoreboard and dynamic ball color functionality.
- Technical challenges and solutions.
- Individual team contributions.
- Future development opportunities.

The demonstration materials highlight how virtual reality can recreate the social and competitive experience of a traditional playground game.

---

## 4. Testing and Quality Assurance

During Sprint 5, the team focused on testing the integrated gameplay experience using Unity and Meta Quest headsets.

### Testing Areas

- Room creation and joining.
- Room code validation and error feedback.
- Multiplayer voice communication.
- Automatic background music ducking.
- Player movement and controller interactions.
- Avatar representation and synchronization.
- Ball physics and court interactions.
- Gameplay rules and player rankings.
- Real-time scoreboard updates.
- Tutorial carousel navigation.
- Court indicator visibility.
- End Scene functionality.
- Overall multiplayer gameplay experience.

Testing was used to identify remaining issues, improve usability, and refine the game before the final project demonstration.

---

## 5. Sprint 5 Progress Summary

During Sprint 5, the FourSquare VR team focused on completing the core gameplay experience and improving the overall quality of the game.

One of the major accomplishments was enhancing the **real-time scoreboard and player ranking system**, allowing players to track their performance throughout gameplay. The team also introduced **cartoon-style avatars** and continued improving ball physics, court interactions, and multiplayer synchronization.

The multiplayer communication experience was improved through **automatic music ducking**, which reduces background music volume when players speak. Additional room interaction improvements included uppercase room codes, validation messages, connection error feedback, and animated loading buttons.

The **How To Play tutorial** was redesigned into a four-page interactive carousel with specific VR controller instructions, room creation guidance, ball interaction instructions, and gameplay rules. The tutorial was also updated to match the existing visual style of the game.

Additional improvements included enhanced court indicators, new End Scene meshes, UI refinements, and gameplay bug fixes. The team continued reviewing pull requests, resolving merge conflicts, and testing integrated features on Meta Quest headsets.

Overall, Sprint 5 brought together the major features developed throughout the semester and focused on delivering a polished, accessible, and immersive multiplayer VR experience.

---

## 6. Future Work

Although the core gameplay experience has been developed, several opportunities remain for future improvements.

Potential enhancements include:

- Further refining ball physics and multiplayer synchronization.
- Improving avatar animations and introducing avatar customization.
- Adding an interactive practice mode for new players.
- Introducing additional court environments and game modes.
- Implementing public matchmaking.
- Adding persistent leaderboards and player statistics.
- Improving accessibility and VR comfort settings.
- Conducting additional multiplayer testing across different devices.
- Optimizing gameplay performance and network reliability.

These improvements could further enhance the social, competitive, and immersive aspects of FourSquare VR.

---

## Note on AI Usage

Our team used GitHub Copilot in Visual Studio Code and other AI-assisted development tools throughout the project.

AI tools were used to help generate and explain code, troubleshoot errors, resolve merge conflicts, explore potential implementations, and assist with project documentation.

All AI-generated suggestions were reviewed by team members, who remained responsible for understanding, integrating, testing, and validating the code within the project.

---

## Team Members

| Team Member | Major(s) | Relevant Skills | Responsibilities |
|---|---|---|---|
| Helen Wu | CS/Math | 3D Modeling, Figma, Full-stack Development, Godot | UI/UX design, game assets, City environment, backend development, End Scene enhancements, GitHub repository management, and PR reviews |
| Alfred Tapia | CS | VR, 3D Modeling, Git, Full-stack Development | Multiplayer networking, scoreboard implementation, UI design, gameplay bug fixes, backend development, and PR reviews |
| Gwen Goetz | Vocal Performance | Git, Backend Development, Sound Design | Ball physics, avatar development, sound design, UI enhancements, networking, project management, and PR reviews |
| Sreepriya Damuluru | CS | Full-stack Development, Git | Multiplayer room functionality, voice chat, automatic music ducking, connection feedback, tutorial development, PR reviews, sprint documentation, and poster design |

---
